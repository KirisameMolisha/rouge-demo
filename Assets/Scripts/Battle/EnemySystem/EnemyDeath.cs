using System.Collections;
using UnityEngine;
using Rouge.Battle.Build;
using Rouge.Battle.Combat;
using Rouge.Battle.Loot;
using Rouge.Core.Data;

namespace Rouge.Battle.EnemySystem
{
    /// <summary>
    /// 敌人死亡表现与回收：监听 Health.Died，延迟淡出后通知 EnemySpawner 回池。
    /// 若配置了尸体搜刮（<see cref="CorpseLootable"/>）且本次死亡有战利品，则保留半透明尸体等待玩家搜刮，
    /// 搜空或超时（corpseLifetime）后才淡出回池，兼容 EnemySpawner 的对象池复用。
    /// 不负责扣血/状态切换。
    ///
    /// Phase 2.2 Task B：死亡延迟支持三种取值方式（固定值 / 按死亡动画剪辑长度 / 两者取大），
    /// 默认仍是固定 0.7s，保证既有预制体行为不变；新敌人在预制体里切换模式即可对齐剪辑长度
    /// （Skeleton 剪辑约 1.35s，Necro / Bringer 按各自剪辑长度）。
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class EnemyDeath : MonoBehaviour
    {
        /// <summary>死亡延迟的取值方式。</summary>
        public enum DeathDelayMode
        {
            /// <summary>只使用固定 deathDelay（旧行为，默认）。</summary>
            Fixed = 0,

            /// <summary>只使用死亡动画剪辑长度；没有剪辑时回退到固定 deathDelay。</summary>
            AnimationClip = 1,

            /// <summary>固定值与剪辑长度取较大者（保证动画一定播完）。</summary>
            MaxOfBoth = 2
        }

        [Header("死亡表现")]
        [Tooltip("死亡延迟（秒）：从死亡到开始淡出 / 进入尸体状态的时间。Fixed 模式下直接使用该值。")]
        [SerializeField] private float deathDelay = 0.7f;

        [Tooltip("死亡延迟取值方式：Fixed=固定值（向后兼容）；AnimationClip=按死亡剪辑长度；MaxOfBoth=两者取大。")]
        [SerializeField] private DeathDelayMode deathDelayMode = DeathDelayMode.Fixed;

        [SerializeField] private float fadeDuration = 0.25f;
        [SerializeField] private bool fadeOut = true;
        [SerializeField] private SpriteRenderer[] renderers;
        [SerializeField] private EnemyView view;

        [Header("死亡延迟的动画来源（可选，留空自动查找）")]
        [Tooltip("敌人动画层；配置后直接读取 deathClip 长度。留空时自动 GetComponent。")]
        [SerializeField] private EnemyAnimation enemyAnimation;

        [Tooltip("动画器；没有 EnemyAnimation 时从控制器的剪辑里按名字找 death / die / dead 剪辑。留空时自动 GetComponent。")]
        [SerializeField] private Animator animator;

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

        /// <summary>预制体上配置的固定死亡延迟（秒）。</summary>
        public float DeathDelay { get { return deathDelay; } }

        /// <summary>当前实际生效的死亡延迟（秒）：按 <see cref="DeathDelayMode"/> 解析剪辑后得到。</summary>
        public float EffectiveDeathDelay { get { return ResolveDeathDelay(); } }

        /// <summary>死亡延迟取值方式。</summary>
        public DeathDelayMode DelayMode { get { return deathDelayMode; } }

        private void Awake()
        {
            if (view == null) view = GetComponent<EnemyView>();
            if (enemyAnimation == null) enemyAnimation = GetComponent<EnemyAnimation>();
            if (animator == null) animator = GetComponent<Animator>();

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

        /// <summary>运行时覆盖固定死亡延迟（秒）；不影响 AnimationClip / MaxOfBoth 模式下取剪辑长度的行为。</summary>
        public void SetDeathDelay(float seconds)
        {
            deathDelay = Mathf.Max(0f, seconds);
        }

        /// <summary>运行时切换死亡延迟取值方式（例如检验点 / 撤离刷怪统一按剪辑长度）。</summary>
        public void SetDeathDelayMode(DeathDelayMode mode)
        {
            deathDelayMode = mode;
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

            // M5：击杀给技能树经验（每杀 15 点，30 点换 1 个技能点）。服务不存在时（无据点载荷直启战斗）静默跳过。
            PlayerSkillTreeService skillTree = PlayerSkillTreeService.Active;
            if (skillTree != null)
            {
                skillTree.AddKillProgress(SkillTreeCatalog.KillExpPerKill);
            }

            _routine = StartCoroutine(DeathRoutine());
        }

        private IEnumerator DeathRoutine()
        {
            float delay = ResolveDeathDelay();
            if (delay > 0f)
            {
                yield return new WaitForSeconds(delay);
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

        /// <summary>按 <see cref="DeathDelayMode"/> 解析死亡延迟，任何异常配置都回退到固定值。</summary>
        private float ResolveDeathDelay()
        {
            float fixedDelay = Mathf.Max(0f, deathDelay);

            switch (deathDelayMode)
            {
                case DeathDelayMode.AnimationClip:
                {
                    float clipLength = ResolveDeathClipLength();
                    return clipLength > 0f ? clipLength : fixedDelay;
                }

                case DeathDelayMode.MaxOfBoth:
                    return Mathf.Max(fixedDelay, ResolveDeathClipLength());

                default:
                    return fixedDelay;
            }
        }

        /// <summary>
        /// 解析死亡动画剪辑长度：优先 EnemyAnimation.deathClip；
        /// 否则从 Animator 控制器的剪辑里找名字含 death / die / dead 的最长者；都没有返回 0。
        /// </summary>
        private float ResolveDeathClipLength()
        {
            if (enemyAnimation != null)
            {
                float length = enemyAnimation.DeathClipLength;
                if (length > 0f)
                {
                    return length;
                }
            }

            if (animator == null || animator.runtimeAnimatorController == null)
            {
                return 0f;
            }

            AnimationClip[] clips = animator.runtimeAnimatorController.animationClips;
            float best = 0f;
            for (int i = 0; i < clips.Length; i++)
            {
                AnimationClip clip = clips[i];
                if (clip == null || !IsDeathClipName(clip.name))
                {
                    continue;
                }

                if (clip.length > best)
                {
                    best = clip.length;
                }
            }

            return best;
        }

        private static bool IsDeathClipName(string clipName)
        {
            if (string.IsNullOrEmpty(clipName))
            {
                return false;
            }

            string lower = clipName.ToLowerInvariant();
            return lower.Contains("death") || lower.Contains("die") || lower.Contains("dead");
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
