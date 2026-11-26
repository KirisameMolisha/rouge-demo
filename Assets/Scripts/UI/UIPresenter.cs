namespace Rouge.UI
{
    /// <summary>
    /// 轻量 MVP Presenter 基类：持有 View（面板）并管理绑定/解绑。
    ///
    /// 约定：
    ///   · Presenter 是纯 C#，通过构造注入服务接口（ISaveService / SettingsService）；
    ///   · Panel 在 OnInitialize 里 new Presenter 并 Bind(this)；
    ///   · 面板销毁或隐藏时调用 Unbind，避免事件悬挂；
    ///   · 子类在 OnBind 里订阅 View 事件或首次刷新数据。
    /// </summary>
    /// <typeparam name="TView">面板类型（必须继承 UIPanel）。</typeparam>
    public abstract class UIPresenter<TView> where TView : UIPanel
    {
        public TView View { get; private set; }

        public bool IsBound { get { return View != null; } }

        public void Bind(TView view)
        {
            if (View == view) return;
            Unbind();
            View = view;
            if (View != null) OnBind();
        }

        public void Unbind()
        {
            if (View == null) return;
            TView old = View;
            View = null;
            OnUnbind(old);
        }

        protected virtual void OnBind() { }

        protected virtual void OnUnbind(TView view) { }
    }
}
