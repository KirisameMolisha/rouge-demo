using System.Collections;
using UnityEngine;
using Rouge.Battle.Combat;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>
    /// 敌人死亡表现与回收：监听 Health.Died，延迟淡出后通知 EnemySpawner 回池。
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

        private Health _health;
        private EnemySpawner _spawner;
        private Color[] _baseColors;
        private Coroutine _routine;

        private void Awake()
        {
            if (view == null) view = GetComponent<EnemyView>();
            if (renderers == null || renderers.Length == 0)
            {
                renderers = GetComponentsInChildren<SpriteRenderer>(true);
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
        }

        private void OnDisable()
        {
            if (_health != null)
            {
                _health.Died -= OnDied;
            }

            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
            }
        }

        public void Initialize(EnemySpawner spawner)
        {
            _spawner = spawner;
        }

        public void ResetForSpawn()
        {
            if (_routine != null)
            {
                StopCoroutine(_routine);
                _routine = null;
            }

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

            if (fadeOut && fadeDuration > 0f && renderers != null)
            {
                float elapsed = 0f;
                while (elapsed < fadeDuration)
                {
                    elapsed += Time.deltaTime;
                    float alpha = 1f - Mathf.Clamp01(elapsed / fadeDuration);
                    SetAlpha(alpha);
                    yield return null;
                }
            }

            _routine = null;

            if (_spawner != null)
            {
                _spawner.Release(gameObject);
            }
            else
            {
                gameObject.SetActive(false);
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
