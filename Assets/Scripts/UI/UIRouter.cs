using System;
using System.Collections.Generic;
using UnityEngine;

namespace Rouge.UI
{
    /// <summary>
    /// 轻量栈式面板路由：维护打开顺序、面板注册表与“返回”语义。
    ///
    /// 职责边界：
    ///   · 只管“谁开着、顺序如何、返回键给谁”，不管面板内部控件；
    ///   · 真正的显隐交给 UIPanel（内部再用 UIPanelFade 做表现）；
    ///   · 不依赖 MonoBehaviour，可在主菜单/战斗场景各自 new 一个，生命周期跟随场景。
    /// </summary>
    public sealed class UIRouter
    {
        private readonly List<UIPanel> stack = new List<UIPanel>();
        private readonly Dictionary<UIPanelId, UIPanel> registry = new Dictionary<UIPanelId, UIPanel>();

        public event Action<UIPanel> PanelOpened;
        public event Action<UIPanel> PanelClosed;

        public int OpenPanelCount { get { return stack.Count; } }

        public UIPanel Top { get { return stack.Count > 0 ? stack[stack.Count - 1] : null; } }

        public IEnumerable<UIPanel> RegisteredPanels { get { return registry.Values; } }

        /// <summary>注册面板并注入路由引用。重复注册同一实例是安全的。</summary>
        public void Register(UIPanel panel)
        {
            if (panel == null) return;

            panel.EnsureInitialized();
            panel.Router = this;

            UIPanelId id = panel.PanelId;
            if (id != UIPanelId.None)
            {
                UIPanel existing;
                if (registry.TryGetValue(id, out existing) && existing != null && existing != panel)
                {
                    Debug.LogWarning("[UIRouter] 面板标识重复：" + id + "，后注册的 " + panel.name + " 会覆盖 " + existing.name);
                }

                registry[id] = panel;
            }

            if (panel.IsOpen && !stack.Contains(panel))
            {
                stack.Add(panel);
            }
        }

        public void RegisterAll(IEnumerable<UIPanel> panels)
        {
            if (panels == null) return;
            foreach (UIPanel panel in panels) Register(panel);
        }

        public void Unregister(UIPanel panel)
        {
            if (panel == null) return;

            stack.Remove(panel);

            UIPanelId id = panel.PanelId;
            UIPanel registered;
            if (id != UIPanelId.None && registry.TryGetValue(id, out registered) && registered == panel)
            {
                registry.Remove(id);
            }

            if (panel.Router == this) panel.Router = null;
        }

        public UIPanel Find(UIPanelId id)
        {
            UIPanel panel;
            return registry.TryGetValue(id, out panel) ? panel : null;
        }

        public bool IsOpen(UIPanel panel)
        {
            return panel != null && stack.Contains(panel);
        }

        /// <summary>按标识打开；找不到时返回 false。</summary>
        public bool Open(UIPanelId id)
        {
            UIPanel panel = Find(id);
            if (panel == null)
            {
                Debug.LogWarning("[UIRouter] 未注册的面板：" + id);
                return false;
            }

            Open(panel);
            return true;
        }

        /// <summary>
        /// 打开面板。已打开的面板会被提到栈顶，不重复入栈。
        /// 面板若属于某个互斥分组（<see cref="UIPanelGroup"/>），先把同组其它已打开面板关掉，
        /// 保证「设置 / 存档槽」「背包 / 搜刮」这类全屏模态永远只有一层。
        /// </summary>
        public void Open(UIPanel panel)
        {
            if (panel == null) return;

            panel.EnsureInitialized();
            CloseGroupExcept(panel);

            if (!panel.IsOpen)
            {
                stack.Add(panel);
                panel.ShowInternal();
                PanelOpened?.Invoke(panel);
                return;
            }

            if (Top != panel)
            {
                stack.Remove(panel);
                stack.Add(panel);
            }
        }

        /// <summary>关闭同分组里除 opening 以外的全部已打开面板。</summary>
        private void CloseGroupExcept(UIPanel opening)
        {
            UIPanelGroup group = opening.PanelGroup;
            if (group == UIPanelGroup.None) return;

            // 倒序遍历：Close 会从 stack 里移除元素，倒序删除不会打乱尚未访问的下标。
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                UIPanel other = stack[i];
                if (other == null || ReferenceEquals(other, opening)) continue;
                if (other.PanelGroup != group) continue;

                Close(other);
            }
        }

        /// <summary>关闭指定面板（不要求它在栈顶；用于“全部关闭”或外部强制关闭）。</summary>
        public void Close(UIPanel panel)
        {
            if (panel == null) return;

            bool wasOpen = stack.Remove(panel);
            if (panel.IsOpen) panel.HideInternal();
            if (wasOpen) PanelClosed?.Invoke(panel);
        }

        /// <summary>
        /// 处理一次“返回”：栈顶面板优先消费（下拉/弹窗），否则关闭栈顶。
        /// 返回 false 表示当前没有可返回的面板（调用方可据此退出游戏/切场景）。
        /// </summary>
        public bool Back()
        {
            UIPanel top = Top;
            if (top == null) return false;

            if (top.HandleBackInternal()) return true;

            Close(top);
            return true;
        }

        public void CloseAll()
        {
            for (int i = stack.Count - 1; i >= 0; i--)
            {
                UIPanel panel = stack[i];
                stack.RemoveAt(i);
                if (panel.IsOpen) panel.HideInternal();
                PanelClosed?.Invoke(panel);
            }
        }

        /// <summary>场景切换时清空注册表与栈（不触发关闭动画）。</summary>
        public void Clear()
        {
            stack.Clear();
            registry.Clear();
        }
    }
}
