using System.Collections;
using UnityEngine;
using Rouge.Battle.Combat;
using Rouge.Battle.Loot;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>
    /// 敌人死亡表现与回收：监听 Health.Died，延迟淡出后通知 EnemySpawner 回池。
    /// 若配置了尸体搜刮（<see cref="CorpseLootable"/>）且本次死亡有战利品，则保留半透明尸体等待玩家搜刮，
    /// 搜空或超时（corpseLifetime）后才淡出回池，兼容 EnemySpawner 的对象池复用。
    /// 不负责扣血/状态切换。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyDeath : MonoBehaviour
    {
        [SerializeField] private float deathDelay = 0.7f;
        [SerializeField] private float fadeDuration = 0.25f;
        [SerializeField] private bool fadeOut = true;
        [SerializeField] private SpriteRenderer[] renderers;
        [SerializeField] private EnemyView view;

        [Header("尸体搜刮（可选，留空自动查找）")]
        [SerializeField] private CorpseLootable corpseLootable;
        [SerializeField] private bool keepCorpseForLoot = true;
        [SerializeField, Range(0f, 1f)] private float corpseAlpha = 0.55f;
        [SerializeField, Min(0f)] private float corpseLifetime = 60f;

        private Health _health;
        private EnemySpawner _spawner;
        private Color[] _baseColors;
        private Coroutine _routine;
        private Coroutine _corpseReleaseRoutine;
        private bool _corpseMode;
        private float _corpseDespawnAt;

        private void Awake()
        {
            if (view == null) view = GetComponent<EnemyView>();
            if (renderers == null || renderers.Length == 0)
            {
                renderers = GetComponentsInChildren<SpriteRenderer>(true);
            }

            if (corpseLootable == null)
            {
                corpseLootable = GetComponent<CorpseLootable>();
                if (corpseLootable == null)
                {
                    corpseLootable = GetComponentInChildren<CorpseLootable>(true);
                }
            }

            _health = GetComponent<Health>();
            CacheBaseColors();
        }

        private void OnEnable()
        {
            if (_health == null) _health = GetComponent<Health>();
            if (_health != null)
            {
                _health.Died += OnDied;
            }

            if (corpseLootable != null)
            {
                corpseLootable.Depleted += OnCorpseDepleted;
            }

            // 对象池复用：重新激活时把上一次死亡残留的尸体状态清掉。
            ResetCorpseState();
        }

        private void OnDisable()
        {
            if (_health != null)
            {
                _health.Died -= OnDied;
            }

            if (corpseLootable != null)
            {
                corpseLootable.Depleted -= OnCorpseDepleted;
                corpseLootable.DeactivateCorpse();
            }

            StopAllRoutines();
            _corpseMode = false;
        }

        private void Update()
        {
            if (!_corpseMode || corpseLifetime <= 0f)
            {
                return;
            }

            if (Time.time < _corpseDespawnAt || _corpseReleaseRoutine != null)
            {
                return;
            }

            _corpseReleaseRoutine = StartCoroutine(CorpseReleaseRoutine());
        }

        public void Initialize(EnemySpawner spawner)
        {
            _spawner = spawner;
        }

        public void ResetForSpawn()
        {
            StopAllRoutines();
            ResetCorpseState();
            RestoreColors();

            if (view != null)
            {
                view.ResetView();
            }
        }

        private void OnDied(DeathCause cause)
        {
            if (_routine != null)
            {
                return;
            }

            _routine = StartCoroutine(DeathRoutine());
        }

        private IEnumerator DeathRoutine()
        {
            if (deathDelay > 0f)
            {
                yield return new WaitForSeconds(deathDelay);
            }

            if (TryEnterCorpseMode())
            {
                // 尸体留在场上，等待搜刮或超时；本协程到此结束。
                _routine = null;
                yield break;
            }

            yield return FadeAlpha(1f, 0f);

            _routine = null;
            ReleaseToSpawner();
        }

        /// <summary>无战利品或未启用时返回 false，走原有“淡出回池”流程。</summary>
        private bool TryEnterCorpseMode()
        {
            if (!keepCorpseForLoot || corpseLootable == null)
            {
                return false;
            }

            DeathCause cause = _health != null ? _health.LastDeathCause : DeathCause.HpZero;
            if (!corpseLootable.PrepareCorpse(cause))
            {
                return false;
            }

            _corpseMode = true;
            SetAlpha(corpseAlpha);
            _corpseDespawnAt = corpseLifetime > 0f ? Time.time + corpseLifetime : 0f;
            return true;
        }

        private void OnCorpseDepleted(CorpseLootable corpse)
        {
            if (!_corpseMode || _corpseReleaseRoutine != null)
            {
                return;
            }

            _corpseReleaseRoutine = StartCoroutine(CorpseReleaseRoutine());
        }

        private IEnumerator CorpseReleaseRoutine()
        {
            SetAlpha(corpseAlpha);
            yield return FadeAlpha(corpseAlpha, 0f);

            _corpseReleaseRoutine = null;
            _corpseMode = false;
            ReleaseToSpawner();
        }

        private IEnumerator FadeAlpha(float from, float to)
        {
            if (!fadeOut || fadeDuration <= 0f || renderers == null || renderers.Length == 0)
            {
                yield break;
            }

            float elapsed = 0f;
            while (elapsed < fadeDuration)
            {
                elapsed += Time.deltaTime;
                SetAlpha(Mathf.Lerp(from, to, Mathf.Clamp01(elapsed / fadeDuration)));
                yield return null;
            }

            SetAlpha(to);
        }

        private void ReleaseToSpawner()
        {
            if (_spawner != null)
            {
                _spawner.Release(gameObject);
            }
            else
            {
                gameObject.SetActive(false);
            }
        }

        private void ResetCorpseState()
        {
            _corpseMode = false;
            _corpseDespawnAt = 0f;

            if (corpseLootable != null)
            {
                corpseLootable.DeactivateCorpse();
            }
        }

        private void StopAllRoutines()
        {
            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
            }

            if (_corpseReleaseRoutine != null)
            {
                StopCoroutine(_corpseReleaseRoutine);
                _corpseReleaseRoutine = null;
            }
        }

        private void CacheBaseColors()
        {
            if (renderers == null)
            {
                _baseColors = null;
                return;
            }

            _baseColors = new Color[renderers.Length];
            for (int i = 0; i < renderers.Length; i++)
            {
                _baseColors[i] = renderers[i] != null ? renderers[i].color : Color.white;
            }
        }

        private void RestoreColors()
        {
            if (renderers == null || _baseColors == null)
            {
                return;
            }

            for (int i = 0; i < renderers.Length && i < _baseColors.Length; i++)
            {
                if (renderers[i] != null)
                {
                    renderers[i].color = _baseColors[i];
                }
            }
        }

        private void SetAlpha(float alpha)
        {
            if (renderers == null || _baseColors == null)
            {
                return;
            }

            for (int i = 0; i < renderers.Length && i < _baseColors.Length; i++)
            {
                if (renderers[i] == null)
                {
                    continue;
                }

                Color color = _baseColors[i];
                color.a = _baseColors[i].a * Mathf.Clamp01(alpha);
                renderers[i].color = color;
            }
        }
    }
}
