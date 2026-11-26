using Rouge.Save;

namespace Rouge.UI
{
    /// <summary>
    /// 轻量组合根：集中创建 SaveService / SettingsService，避免面板各自 new 出不同实例。
    ///
    /// 说明：
    ///   · 现在没有 Boot 场景，因此采用“首次访问时惰性创建”；
    ///   · 未来接入正式启动流程时，在 Boot 里调用 Initialize(自定义目录) 即可覆盖；
    ///   · 自动化测试可以先 Shutdown() 再 Initialize(临时目录)，避免碰真实存档。
    /// </summary>
    public static class AppServices
    {
        private static ISaveService saveService;
        private static SettingsService settingsService;
        private static bool initialized;

        public static bool IsInitialized { get { return initialized; } }

        public static ISaveService Save
        {
            get
            {
                Initialize();
                return saveService;
            }
        }

        public static SettingsService Settings
        {
            get
            {
                Initialize();
                return settingsService;
            }
        }

        /// <summary>
        /// 初始化服务。重复调用是幂等的；已初始化后再次传不同目录不会生效，
        /// 测试请先调用 <see cref="Shutdown"/>。
        /// </summary>
        public static void Initialize(string saveRootDirectory = null)
        {
            if (initialized) return;

            saveService = new SaveService(saveRootDirectory);
            settingsService = new SettingsService(saveService);
            initialized = true;
        }

        /// <summary>清空单例（仅测试/热重载使用）。</summary>
        public static void Shutdown()
        {
            saveService = null;
            settingsService = null;
            initialized = false;
        }
    }
}
