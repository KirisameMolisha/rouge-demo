using System.Collections.Generic;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.Loot
{
    /// <summary>
    /// 可交互物统一契约（搜刮容器 / 地面掉落 / 敌人尸体 共用）。
    /// 交互流程（由 T3 玩家侧驱动）：
    ///   ① 找最近的 <see cref="IInteractable"/>（CanInteract == true）
    ///   ② 按 F → <see cref="BeginInteract"/>（成功返回 true，开始读条并要求玩家定身）
    ///   ③ 每帧 <see cref="TickInteract"/>(deltaTime)，返回 true 表示完成
    ///   ④ 读条期间按移动 / 攻击 / 受击 / 取消 → 调用 <see cref="CancelInteract"/> 或由实现自身打断
    /// 约定：读条被打断不消耗任何资源；只有 TickInteract 返回 true 才算真正完成。
    /// </summary>
    public interface IInteractable
    {
        /// <summary>屏幕提示文案，例如"按 F 搜刮"；不可交互时返回空串。</summary>
        string InteractPrompt { get; }

        /// <summary>交互判定与 UI 定位用的世界坐标（2D）。</summary>
        Vector2 InteractPosition { get; }

        /// <summary>当前是否可交互（隐藏容器未显形、容器已损毁、尸体已取空等都要返回 false）。</summary>
        bool CanInteract { get; }

        /// <summary>本次交互需要的读条时长（秒）；0 表示瞬时交互（如地面直接拾取）。</summary>
        float InteractDuration { get; }

        /// <summary>开始读条；返回 false 表示本次交互没开始（距离 / 状态不满足）。</summary>
        bool BeginInteract(GameObject interactor);

        /// <summary>推进读条；返回 true 表示已完成，false 表示仍在进行或已中断。</summary>
        bool TickInteract(float deltaTime);

        /// <summary>取消读条（主动移动 / 按 Esc / 攻击等），不消耗资源。</summary>
        void CancelInteract();
    }

    /// <summary>
    /// 可选契约：给 T4 的读条进度条 / 定身提示用。
    /// 不作为 <see cref="IInteractable"/> 的必备成员，避免第三方实现被强行绑死。
    /// </summary>
    public interface IInteractionProgressSource
    {
        /// <summary>0~1 的读条进度。</summary>
        float InteractProgress { get; }

        /// <summary>是否正在读条。</summary>
        bool IsInteracting { get; }

        /// <summary>当前交互者（未在交互时为 null）。</summary>
        GameObject Interactor { get; }
    }

    /// <summary>
    /// 战利品接收方（由 T3 的玩家背包适配器 / T4 的 UI 实现）。
    /// <see cref="TryCollect"/> 返回实际收下的数量：0 = 背包满（物品留在原地），小于 count = 部分收下。
    /// </summary>
    public interface ILootCollector
    {
        int TryCollect(ItemDefinitionSO item, int count);
    }

    /// <summary>交互者查找辅助：从交互者自身或父级上找 <see cref="ILootCollector"/>。</summary>
    public static class LootInteractorUtility
    {
        /// <summary>找交互者的战利品接收方；找不到返回 null（此时由 UI 事件接管）。</summary>
        public static ILootCollector FindCollector(GameObject interactor)
        {
            if (interactor == null)
            {
                return null;
            }

            return interactor.GetComponentInParent<ILootCollector>();
        }

        /// <summary>找交互者的血量组件（用于"受击打断读条"）；找不到返回 null。</summary>
        public static Rouge.Battle.Combat.Health FindHealth(GameObject interactor)
        {
            if (interactor == null)
            {
                return null;
            }

            return interactor.GetComponentInParent<Rouge.Battle.Combat.Health>();
        }

        /// <summary>把若干堆战利品依次塞给接收方，收不下的保留在原列表里（背包满不禁用开箱）。</summary>
        public static void PushStacks(List<LootStack> stacks, ILootCollector collector)
        {
            if (stacks == null || collector == null)
            {
                return;
            }

            for (int i = stacks.Count - 1; i >= 0; i--)
            {
                LootStack stack = stacks[i];
                if (stack.IsEmpty)
                {
                    stacks.RemoveAt(i);
                    continue;
                }

                int accepted = Mathf.Clamp(collector.TryCollect(stack.Item, stack.Count), 0, stack.Count);
                if (accepted <= 0)
                {
                    continue;
                }

                if (accepted >= stack.Count)
                {
                    stacks.RemoveAt(i);
                }
                else
                {
                    stacks[i] = stack.WithCount(stack.Count - accepted);
                }
            }
        }
    }
}
