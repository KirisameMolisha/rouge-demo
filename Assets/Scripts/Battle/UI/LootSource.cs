using System;
using System.Collections.Generic;
using Rouge.Battle.Inventory;
using Rouge.Battle.Loot;
using Rouge.Battle.Player;
using Rouge.Core.Data;
using UnityEngine;

namespace Rouge.Battle.UI
{
    /// <summary>
    /// ▸ 模块：ILootSource（双栏搜刮中“左栏战利品来源”的统一抽象）
    ///   是什么：<see cref="LootContainer"/> 与 <see cref="CorpseLootable"/> 的拾取能力并不一致
    ///           （容器有 TryTake，尸体没有逐堆接口），UI 用这一层统一成“列表 + 逐堆 TryTake”，
    ///           新来源（例如后续的地面战利品堆）只需再实现一个适配器。
    ///   约束：适配器由 <see cref="LootSourceFactory"/> 创建，负责订阅/退订底层事件，Dispose 必须幂等。
    /// </summary>
    public interface ILootSource : IDisposable
    {
        /// <summary>左栏标题，例如“普通容器”。</summary>
        string Title { get; }

        /// <summary>底层对象（MonoBehaviour），用于面板判断“又重新交互了同一个对象”。</summary>
        UnityEngine.Object Owner { get; }

        /// <summary>来源是否仍然有效（容器未被销毁、尸体未被回收）。</summary>
        bool IsAvailable { get; }

        /// <summary>是否已经打开过（未打开的容器不应展示战利品）。</summary>
        bool IsOpened { get; }

        /// <summary>列表是否为空。</summary>
        bool IsDepleted { get; }

        /// <summary>剩余堆数。</summary>
        int StackCount { get; }

        /// <summary>剩余物品总件数。</summary>
        int TotalItemCount { get; }

        /// <summary>当前是否允许从本来源逐堆拾取。</summary>
        bool CanTake { get; }

        /// <summary>不允许拾取时给玩家的中文原因。</summary>
        string TakeBlockedReason { get; }

        /// <summary>战利品列表（运行时只读视图）。</summary>
        IReadOnlyList<LootStack> Entries { get; }

        /// <summary>列表内容变化。</summary>
        event Action Changed;

        /// <summary>来源被搜刮一空（面板据此自动关闭）。</summary>
        event Action Depleted;

        /// <summary>拾取第 index 堆尽量多进 collector，返回是否至少拾取到 1 件。</summary>
        bool TryTake(int index, ILootCollector collector, out ItemDefinitionSO item, out int count);
    }

    /// <summary>
    /// 把 <see cref="IInventoryService"/> 适配成容器需要的 <see cref="ILootCollector"/>。
    /// 若该服务背后是场景里的 <see cref="PlayerInventory"/>，拾取会委派给玩家背包自身的
    /// <see cref="PlayerInventory.TryCollect"/>：双栏 UI 与容器 / 尸体 / 地面掉落因此共用
    /// 「先融合、再格位、再负重」的同一套规则（GDD 3.4），避免 UI 侧直接 TryAddItem 漏掉 Build 升阶。
    /// </summary>
    public sealed class InventoryLootCollector : ILootCollector
    {
        private readonly IInventoryService inventory;
        private PlayerInventory fusionAwareCollector;

        public InventoryLootCollector(IInventoryService inventoryService)
        {
            inventory = inventoryService;
        }

        /// <summary>背包服务引用（只读）。</summary>
        public IInventoryService Inventory { get { return inventory; } }

        /// <summary>尽量放入；返回真正接收的件数（0 表示背包已满）。</summary>
        public int TryCollect(ItemDefinitionSO item, int count)
        {
            if (inventory == null || item == null || count <= 0)
            {
                return 0;
            }

            PlayerInventory fusionAware = ResolveFusionAwareCollector();
            if (fusionAware != null)
            {
                return fusionAware.TryCollect(item, count);
            }

            int remaining;
            inventory.TryAddItem(item, count, out remaining);
            return Mathf.Max(0, count - remaining);
        }

        /// <summary>
        /// 解析背包服务背后的 <see cref="PlayerInventory"/>；解析失败不缓存（绑定可能早于 Awake，
        /// 下一次拾取时再解析一次即可）。成功结果会被缓存，避免每次拾取重复查找。
        /// </summary>
        private PlayerInventory ResolveFusionAwareCollector()
        {
            if (fusionAwareCollector == null)
            {
                fusionAwareCollector = PlayerInventory.FindFor(inventory);
            }

            return fusionAwareCollector;
        }
    }

    /// <summary>来源适配器基类：统一事件、空列表与“已通知一空”去重。</summary>
    public abstract class LootSourceBase : ILootSource
    {
        private bool depletedNotified;

        public abstract string Title { get; }
        public abstract UnityEngine.Object Owner { get; }
        public abstract bool IsAvailable { get; }
        public abstract bool IsOpened { get; }
        public abstract bool CanTake { get; }
        public abstract string TakeBlockedReason { get; }
        public abstract IReadOnlyList<LootStack> Entries { get; }

        public event Action Changed;
        public event Action Depleted;

        public bool IsDepleted
        {
            get
            {
                IReadOnlyList<LootStack> entries = Entries;
                return entries == null || entries.Count == 0;
            }
        }

        public int StackCount
        {
            get
            {
                IReadOnlyList<LootStack> entries = Entries;
                return entries != null ? entries.Count : 0;
            }
        }

        public int TotalItemCount
        {
            get
            {
                IReadOnlyList<LootStack> entries = Entries;
                if (entries == null)
                {
                    return 0;
                }

                int total = 0;
                for (int i = 0; i < entries.Count; i++)
                {
                    total += entries[i].Count;
                }

                return total;
            }
        }

        public abstract bool TryTake(int index, ILootCollector collector, out ItemDefinitionSO item, out int count);

        public virtual void Dispose()
        {
        }

        /// <summary>通知列表变化（幂等，不改变数据）。</summary>
        protected void RaiseChanged()
        {
            Changed?.Invoke();
        }

        /// <summary>通知“一空”，同一实例只触发一次。</summary>
        protected void RaiseDepletedOnce()
        {
            if (depletedNotified)
            {
                return;
            }

            depletedNotified = true;
            Depleted?.Invoke();
        }

        /// <summary>重置一空标记（ResetState 后允许再次通知）。</summary>
        protected void ResetDepletedNotification()
        {
            depletedNotified = false;
        }
    }

    /// <summary>容器的战利品来源适配：直接走 <see cref="LootContainer.TryTake"/>。</summary>
    public sealed class ContainerLootSource : LootSourceBase
    {
        private readonly LootContainer container;

        public ContainerLootSource(LootContainer lootContainer)
        {
            container = lootContainer;
            if (container != null)
            {
                container.LootChanged += HandleLootChanged;
                container.Depleted += HandleDepleted;
            }
        }

        public LootContainer Container { get { return container; } }

        public override string Title
        {
            get
            {
                if (container == null)
                {
                    return ConfigUITexts.Loot.ContainerLabel;
                }

                return ContainerTypeDefaults.GetDisplayName(container.Type);
            }
        }

        public override UnityEngine.Object Owner { get { return container; } }

        public override bool IsAvailable { get { return container != null; } }

        public override bool IsOpened { get { return container != null && container.IsOpened; } }

        public override bool CanTake
        {
            get { return container != null && container.IsOpened && !IsDepleted; }
        }

        public override string TakeBlockedReason
        {
            get
            {
                if (container == null)
                {
                    return ConfigUITexts.Loot.ContainerInvalid;
                }

                if (!container.IsOpened)
                {
                    return ConfigUITexts.Loot.ContainerUnopened;
                }

                if (IsDepleted)
                {
                    return ConfigUITexts.Loot.ContainerDepleted;
                }

                return string.Empty;
            }
        }

        public override IReadOnlyList<LootStack> Entries
        {
            get { return container != null ? container.Contents : null; }
        }

        public override bool TryTake(int index, ILootCollector collector, out ItemDefinitionSO item, out int count)
        {
            item = null;
            count = 0;

            if (container == null || collector == null || !CanTake)
            {
                return false;
            }

            IReadOnlyList<LootStack> entries = container.Contents;
            if (entries == null || index < 0 || index >= entries.Count)
            {
                return false;
            }

            LootStack stack = entries[index];
            item = stack.Item;
            if (item == null)
            {
                return false;
            }

            int accepted = container.TryTake(index, stack.Count, collector);
            count = accepted;
            return accepted > 0;
        }

        public override void Dispose()
        {
            if (container != null)
            {
                container.LootChanged -= HandleLootChanged;
                container.Depleted -= HandleDepleted;
            }
        }

        private void HandleLootChanged(LootContainer source)
        {
            RaiseChanged();
            if (IsDepleted)
            {
                RaiseDepletedOnce();
            }
        }

        private void HandleDepleted(LootContainer source)
        {
            RaiseChanged();
            RaiseDepletedOnce();
        }
    }

    /// <summary>
    /// 尸体的战利品来源适配。
    /// 说明：<see cref="CorpseLootable"/> 目前（T2 交付版本）没有公开的 TryTake，只有只读 Contents 与 ForceDeplete；
    ///       因此在 UI 侧做了防御式适配：仅当 Contents 实际是可写的 List&lt;LootStack&gt; 时才允许逐堆拾取，
    ///       否则标记为不可拾取并给出提示。待 T2 补上 TryTake 后，这里替换为直接调用即可。
    /// </summary>
    public sealed class CorpseLootSource : LootSourceBase
    {
        private readonly CorpseLootable corpse;
        private readonly IList<LootStack> mutableContents;

        public CorpseLootSource(CorpseLootable lootable)
        {
            corpse = lootable;
            if (corpse != null)
            {
                corpse.LootChanged += HandleLootChanged;
                corpse.Depleted += HandleDepleted;
                mutableContents = corpse.Contents as IList<LootStack>;
                if (mutableContents != null && mutableContents.IsReadOnly)
                {
                    mutableContents = null;
                }
            }
        }

        public CorpseLootable Corpse { get { return corpse; } }

        public override string Title { get { return ConfigUITexts.Loot.CorpseLabel; } }

        public override UnityEngine.Object Owner { get { return corpse; } }

        public override bool IsAvailable { get { return corpse != null && corpse.IsActive; } }

        public override bool IsOpened { get { return corpse != null; } }

        public override bool CanTake { get { return mutableContents != null && !IsDepleted; } }

        public override string TakeBlockedReason
        {
            get
            {
                if (corpse == null)
                {
                    return ConfigUITexts.Loot.CorpseGone;
                }

                if (mutableContents == null)
                {
                    return ConfigUITexts.Loot.CorpseNotStackable;
                }

                if (IsDepleted)
                {
                    return ConfigUITexts.Loot.CorpseDepleted;
                }

                return string.Empty;
            }
        }

        public override IReadOnlyList<LootStack> Entries
        {
            get { return corpse != null ? corpse.Contents : null; }
        }

        public override bool TryTake(int index, ILootCollector collector, out ItemDefinitionSO item, out int count)
        {
            item = null;
            count = 0;

            if (corpse == null || collector == null || mutableContents == null)
            {
                return false;
            }

            if (index < 0 || index >= mutableContents.Count)
            {
                return false;
            }

            LootStack stack = mutableContents[index];
            item = stack.Item;
            if (item == null)
            {
                return false;
            }

            int accepted = collector.TryCollect(item, stack.Count);
            if (accepted <= 0)
            {
                return false;
            }

            count = accepted;
            if (accepted >= stack.Count)
            {
                mutableContents.RemoveAt(index);
            }
            else
            {
                mutableContents[index] = stack.WithCount(stack.Count - accepted);
            }

            RaiseChanged();

            if (IsDepleted)
            {
                corpse.ForceDeplete();
                RaiseDepletedOnce();
            }

            return true;
        }

        public override void Dispose()
        {
            if (corpse != null)
            {
                corpse.LootChanged -= HandleLootChanged;
                corpse.Depleted -= HandleDepleted;
            }
        }

        private void HandleLootChanged(CorpseLootable source)
        {
            RaiseChanged();
        }

        private void HandleDepleted(CorpseLootable source)
        {
            RaiseChanged();
            RaiseDepletedOnce();
        }
    }

    /// <summary>按场景对象类型创建对应的战利品来源适配器。</summary>
    public static class LootSourceFactory
    {
        /// <summary>尝试把任意交互对象适配为双栏搜刮来源。</summary>
        public static bool TryCreate(object source, out ILootSource lootSource)
        {
            LootContainer container = source as LootContainer;
            if (container != null)
            {
                lootSource = new ContainerLootSource(container);
                return true;
            }

            CorpseLootable corpse = source as CorpseLootable;
            if (corpse != null)
            {
                lootSource = new CorpseLootSource(corpse);
                return true;
            }

            lootSource = null;
            return false;
        }
    }
}
