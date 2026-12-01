using System.Collections.Generic;
using UnityEngine;

namespace Rouge.Battle.Run
{
    /// <summary>
    /// ▸ 模块：BattleTimeScaleLock（全局战斗时间冻结锁）
    ///
    ///   是什么：以「持有者集合 + 引用计数」实现的全局 <see cref="Time.timeScale"/> 冻结锁。
    ///
    ///   为什么需要它：赐福三选一（<see cref="Rouge.Battle.UI.BattleBlessingCoordinator"/>）、
    ///   深渊突变三选一（<see cref="Rouge.Battle.UI.AbyssMutationPanelUI"/>）以及后续任何全屏模态都要临时冻住战斗。
    ///   改造前每个面板各自「先缓存 Time.timeScale → 写 0 → 关闭时写回缓存」，两个面板先后开合就会互相覆盖：
    ///   A 缓存 1 → 写 0；B 缓存 0 → 写 0；A 先关闭写回 1（B 还开着，战斗直接开打）；
    ///   B 后关闭再写回它缓存的 0（战斗永久冻死，玩家卡在面板里）。本类把「谁在冻结」集中登记，
    ///   只有最后一个持有者退出时才恢复进入冻结前的原始值，从而杜绝这类互踩。
    ///
    ///   怎么用：
    ///   <code>
    ///   BattleTimeScaleLock.Acquire(this);   // 打开模态 / 开始回放时
    ///   BattleTimeScaleLock.Release(this);   // 关闭模态时，与 Acquire 必须成对
    ///   </code>
    ///
    ///   约束与设计取舍：
    ///     1. 只在 Unity 主线程使用（<see cref="Time.timeScale"/> 本就只允许主线程写）；
    ///        本类不做线程同步，也不做每帧轮询。
    ///     2. 同一个 owner 重复 <see cref="Acquire"/> 是幂等的（HashSet 去重），不会把计数撑爆，
    ///        因此「打开两次、关闭一次」也能正确恢复；重复 <see cref="Release"/> 同样幂等。
    ///     3. 首个 owner 进入时才缓存原始 timeScale；原始值 ≤ 0 时按 1 兜底，
    ///        避免把「进入前本来就停着」的 0 当成可恢复值，最终把游戏永久锁在 0。
    ///     4. 仍有人持锁时的 Release、以及重复 Acquire，都会重申一次 0：
    ///        Unity 里可能有别的系统（例如结算面板）直接写 Time.timeScale，重申可自愈，
    ///        不至于出现「面板还开着但战斗已经在跑」。
    ///     5. 域重载与换场景不会自动清空静态状态 → <see cref="ResetAll"/> 供开新局 / 卸载时兜底；
    ///        另有 <c>[RuntimeInitializeOnLoadMethod]</c> 在进入播放模式时清空，避免编辑器里残留。
    ///     6. 本类只负责 timeScale，不改 FixedUpdate 步长 / 物理开关 / 输入开关；
    ///        模态期间的交互封锁仍由各面板与 BattleUIModalTracker 负责，两者互不替代。
    /// </summary>
    public static class BattleTimeScaleLock
    {
        /// <summary>当前持有冻结锁的所有者（去重，保证同一 owner 不会重复计数）。</summary>
        private static readonly HashSet<object> Owners = new HashSet<object>();

        /// <summary>进入冻结前的原始 timeScale（已按 ≤0 → 1 兜底）。</summary>
        private static float _cachedTimeScale = 1f;

        /// <summary>当前是否有任何持有者（只读）。</summary>
        public static bool IsLocked
        {
            get { return Owners.Count > 0; }
        }

        /// <summary>当前持有者数量（只读；同一次 Acquire 只计一次）。</summary>
        public static int LockCount
        {
            get { return Owners.Count; }
        }

        /// <summary>进入冻结前缓存的原始 timeScale（诊断 / 断言用，已按 ≤0 → 1 兜底）。</summary>
        public static float CachedTimeScale
        {
            get { return _cachedTimeScale; }
        }

        /// <summary>
        /// 申请冻结。首个持有者会把 <see cref="Time.timeScale"/> 置 0 并缓存原值；
        /// 同一 owner 重复调用不会重复计数。
        /// </summary>
        /// <param name="owner">持有者，通常是调用它的 MonoBehaviour（<c>this</c>）；不允许为 null。</param>
        public static void Acquire(object owner)
        {
            if (owner == null)
            {
                Debug.LogWarning("[时间锁] Acquire 收到 null owner，已忽略（不会冻结战斗）。");
                return;
            }

            // Add 返回 false 表示该 owner 已持锁：保持幂等，但仍然重申一次 0，
            // 以抵御外部代码在持锁期间把 timeScale 改回非 0。
            bool added = Owners.Add(owner);
            if (added && Owners.Count == 1)
            {
                _cachedTimeScale = Time.timeScale > 0f ? Time.timeScale : 1f;
            }

            if (Time.timeScale != 0f)
            {
                Time.timeScale = 0f;
            }
        }

        /// <summary>
        /// 释放冻结。只有最后一个持有者退出时才恢复进入冻结前的原始 timeScale；
        /// 仍有人持锁时会重申 0，避免被外部覆写后战斗偷偷跑起来。
        /// </summary>
        /// <param name="owner">与 <see cref="Acquire"/> 相同的持有者。</param>
        public static void Release(object owner)
        {
            if (owner == null)
            {
                return;
            }

            if (!Owners.Remove(owner))
            {
                Debug.Log("[时间锁] Release(none) " + owner.GetType().Name + " count=" + Owners.Count);
                // 从未持锁 / 已释放：静默忽略，保持幂等，不覆盖别人的时间缩放。
                return;
            }


            if (Owners.Count > 0)
            {
                if (Time.timeScale != 0f)
                {
                    Time.timeScale = 0f;
                }

                return;
            }

            Time.timeScale = _cachedTimeScale > 0f ? _cachedTimeScale : 1f;
            _cachedTimeScale = 1f;
        }

        /// <summary>
        /// 强制清空全部持有者并恢复（结算 / 换局 / 场景卸载兜底）。
        /// 只有在确实有人持锁时才写 timeScale，避免踩到外部手动设置的暂停。
        /// </summary>
        public static void ResetAll()
        {
            bool hadLock = Owners.Count > 0;
            Owners.Clear();

            float restore = _cachedTimeScale > 0f ? _cachedTimeScale : 1f;
            _cachedTimeScale = 1f;

            if (hadLock)
            {
                Time.timeScale = restore;
            }
        }

        /// <summary>进入播放模式时清空静态状态，避免上一次 Play 残留的持有者把新一局冻住。</summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void ResetStaticsOnDomainReload()
        {
            Owners.Clear();
            _cachedTimeScale = 1f;
        }
    }
}
