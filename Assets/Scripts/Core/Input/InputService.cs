using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace Rouge.Core.Input
{
    /// <summary>
    /// 对生成类 RougeInputActions 的薄封装：统一读取输入、启用/禁用、键位改绑与落盘。
    /// 不继承 MonoBehaviour，由 Composition Root 创建并注入；场景切换时注意 Dispose。
    /// </summary>
    public sealed class InputService : IDisposable
    {
        public const string BindingOverridesKey = "rouge.input.bindingOverrides.v1";

        private InputActionRebindingExtensions.RebindingOperation _rebind;

        public RougeInputActions Actions { get; private set; }
        public InputActionAsset Asset { get { return Actions != null ? Actions.asset : null; } }
        public bool IsRebinding { get { return _rebind != null; } }

        public InputService(bool enableActions = true)
        {
            Actions = new RougeInputActions();
            LoadBindingOverrides();
            if (enableActions)
            {
                Actions.Enable();
            }
        }

        public Vector2 Move { get { return Actions.Player.Move.ReadValue<Vector2>(); } }
        public Vector2 AimScreenPosition { get { return Actions.Player.Aim.ReadValue<Vector2>(); } }

        public bool AttackPressed { get { return Actions.Player.Attack.WasPressedThisFrame(); } }
        public bool AttackHeld { get { return Actions.Player.Attack.IsPressed(); } }
        public bool RunHeld { get { return Actions.Player.Run.IsPressed(); } }
        public bool DodgePressed { get { return Actions.Player.Dodge.WasPressedThisFrame(); } }
        public bool SkillQPressed { get { return Actions.Player.SkillQ.WasPressedThisFrame(); } }
        public bool SkillEPressed { get { return Actions.Player.SkillE.WasPressedThisFrame(); } }
        public bool InteractPressed { get { return Actions.Player.Interact.WasPressedThisFrame(); } }
        public bool InventoryPressed { get { return Actions.Player.Inventory.WasPressedThisFrame(); } }

        /// <summary>暂停 / 返回（Esc）。</summary>
        public bool PausePressed { get { return Actions.Player.Pause.WasPressedThisFrame(); } }

        /// <summary>打开主背包（B）。</summary>
        public bool OpenBagPressed { get { return Actions.Player.OpenBag.WasPressedThisFrame(); } }

        /// <summary>打开角色面板（C）。</summary>
        public bool CharacterPressed { get { return Actions.Player.Character.WasPressedThisFrame(); } }

        /// <summary>快捷使用随身补给槽（R）。</summary>
        public bool QuickUsePressed { get { return Actions.Player.QuickUse.WasPressedThisFrame(); } }

        public void Enable()
        {
            if (Actions != null)
            {
                Actions.Enable();
            }
        }

        public void Disable()
        {
            if (Actions != null)
            {
                Actions.Disable();
            }
        }

        public InputAction FindAction(string actionName)
        {
            return Actions != null ? Actions.FindAction(actionName, false) : null;
        }

        public string GetBindingDisplayString(string actionName, int bindingIndex)
        {
            InputAction action = FindAction(actionName);
            if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            {
                return string.Empty;
            }

            return action.GetBindingDisplayString(bindingIndex);
        }

        /// <summary>
        /// 开始交互式改绑。完成后自动保存 override JSON；Esc 取消。
        /// onComplete(true/false) 可用于刷新 UI 文本。
        /// </summary>
        public bool StartRebind(string actionName, int bindingIndex, Action<bool> onComplete = null)
        {
            InputAction action = FindAction(actionName);
            if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            {
                if (onComplete != null)
                {
                    onComplete(false);
                }
                return false;
            }

            CancelRebind();
            _rebind = action.PerformInteractiveRebinding(bindingIndex)
                .WithCancelingThrough("<Keyboard>/escape")
                .OnComplete(operation => FinishRebind(operation, true, onComplete))
                .OnCancel(operation => FinishRebind(operation, false, onComplete));
            _rebind.Start();
            return true;
        }

        public void CancelRebind()
        {
            InputActionRebindingExtensions.RebindingOperation operation = _rebind;
            if (operation == null)
            {
                return;
            }

            _rebind = null;
            operation.Cancel();
            operation.Dispose();
        }

        public void ResetBinding(string actionName, int bindingIndex)
        {
            InputAction action = FindAction(actionName);
            if (action == null || bindingIndex < 0 || bindingIndex >= action.bindings.Count)
            {
                return;
            }

            action.RemoveBindingOverride(bindingIndex);
            SaveBindingOverrides();
        }

        public void ResetAllBindings()
        {
            if (Asset == null)
            {
                return;
            }

            Asset.RemoveAllBindingOverrides();
            SaveBindingOverrides();
        }

        public void SaveBindingOverrides()
        {
            if (Asset == null)
            {
                return;
            }

            PlayerPrefs.SetString(BindingOverridesKey, Asset.SaveBindingOverridesAsJson());
            PlayerPrefs.Save();
        }

        public void LoadBindingOverrides()
        {
            if (Asset == null)
            {
                return;
            }

            string json = PlayerPrefs.GetString(BindingOverridesKey, string.Empty);
            if (string.IsNullOrEmpty(json))
            {
                return;
            }

            try
            {
                Asset.LoadBindingOverridesFromJson(json);
            }
            catch (Exception exception)
            {
                Debug.LogWarning("加载键位覆盖失败，已保留默认键位：" + exception.Message);
            }
        }

        private void FinishRebind(
            InputActionRebindingExtensions.RebindingOperation operation,
            bool success,
            Action<bool> onComplete)
        {
            if (ReferenceEquals(_rebind, operation))
            {
                _rebind = null;
            }

            operation.Dispose();

            if (success)
            {
                SaveBindingOverrides();
            }

            if (onComplete != null)
            {
                onComplete(success);
            }
        }

        public void Dispose()
        {
            CancelRebind();
            if (Actions != null)
            {
                Actions.Disable();
                Actions.Dispose();
                Actions = null;
            }
        }
    }
}
