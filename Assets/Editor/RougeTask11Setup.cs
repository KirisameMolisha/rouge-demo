using UnityEditor;
using UnityEditor.Animations;
using UnityEngine;
using Rouge.Battle.Combat;
using Rouge.Battle.Player;
using Rouge.Battle.EnemySystem;

namespace Rouge.EditorTools
{
    /// <summary>
    /// Phase 1.3 验收修复：重建 Joanna AnimatorController，并给 Player/Enemy Prefab 挂 Animator。
    /// 只作为编辑器工具，不进入运行时构建。
    /// </summary>
    public static class RougeTask11Setup
    {
        private const string PlayerControllerPath = "Assets/Animators/Player.controller";
        private const string PlayerBackupPath = "Assets/Animators/Player.legacy.controller";
        private const string PlayerBackupPrefix = "Assets/Animators/Player.legacy.";
        private const string PlayerPrefabPath = "Assets/Prefabs/Player/Joanna.prefab";
        private const string EnemyControllerPath = "Assets/Animators/Enemies/Skeleton.controller";
        private const string EnemyPrefabPath = "Assets/Prefabs/Enemy/SkeletonEnemy.prefab";

        [MenuItem("Rouge/Task11/Apply Animator Integration")]
        public static void ApplyAll()
        {
            BuildPlayerController();
            EnsureEnemyLayerWeight();
            ConfigurePlayerPrefab();
            ConfigureEnemyPrefab();
            AssetDatabase.SaveAssets();
            AssetDatabase.Refresh();
            Debug.Log("[RougeTask11] Animator integration applied.");
        }

        private static void BuildPlayerController()
        {
            AnimatorController existing = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
            if (existing != null)
            {
                // 不删除旧 controller：移动到备份路径，保留回滚能力；同时避免 DeleteAsset 被安全策略拦截。
                string backupPath = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerBackupPath) == null
                    ? PlayerBackupPath
                    : NextBackupPath();

                string moveError = AssetDatabase.MoveAsset(PlayerControllerPath, backupPath);
                if (!string.IsNullOrEmpty(moveError))
                {
                    Debug.LogError("[RougeTask11] Move player controller failed: " + moveError);
                    return;
                }
            }

            AnimatorController controller = AnimatorController.CreateAnimatorControllerAtPath(PlayerControllerPath);
            if (controller == null)
            {
                Debug.LogError("[RougeTask11] Create player controller failed.");
                return;
            }

            controller.AddParameter("isMoving", AnimatorControllerParameterType.Bool);
            controller.AddParameter("comboIndex", AnimatorControllerParameterType.Int);
            controller.AddParameter("hurt", AnimatorControllerParameterType.Trigger);
            controller.AddParameter("death", AnimatorControllerParameterType.Trigger);

            AnimatorControllerLayer[] layers = controller.layers;
            layers[0].defaultWeight = 1f;
            controller.layers = layers;

            AnimatorStateMachine sm = controller.layers[0].stateMachine;
            for (int i = sm.states.Length - 1; i >= 0; i--)
            {
                sm.RemoveState(sm.states[i].state);
            }

            AnimatorState idle = AddState(sm, "Idle", "Assets/Animations/BaseAction/Joanna-Idle.anim");
            AddState(sm, "Move", "Assets/Animations/BaseAction/Joanna-walk.anim");
            AddState(sm, "Run", "Assets/Animations/Run/Joanna-RunningRight.anim");
            AddState(sm, "Dodge", "Assets/Animations/BaseAction/Joanna-dashing.anim");
            AddState(sm, "Attack1", "Assets/Animations/Attacks/Keep/Joanna-ComboAtk-1.anim");
            AddState(sm, "Attack2", "Assets/Animations/Attacks/Keep/Joanna-ComboAtk-2.anim");
            AddState(sm, "Attack3", "Assets/Animations/Attacks/Keep/Joanna-ComboAtk-3.anim");
            AddState(sm, "SkillQ", "Assets/Animations/Casts/keep/Joanna-HolySlash-Full.anim");
            AddState(sm, "SkillE", "Assets/Animations/Casts/keep/Joanna-LightCut-Full.anim");
            AddState(sm, "Hurt", "Assets/Animations/BaseAction/Joanna-hurt.anim");
            AddState(sm, "Dead", "Assets/Animations/BaseAction/Joanna-death.anim");
            sm.defaultState = idle;

            EditorUtility.SetDirty(controller);
            AssetDatabase.SaveAssets();
            Debug.Log("[RougeTask11] Player.controller states=" + sm.states.Length + ", default=" + sm.defaultState.name);
        }

        private static string NextBackupPath()
        {
            for (int index = 2; index < 100; index++)
            {
                string path = PlayerBackupPrefix + index + ".controller";
                if (AssetDatabase.LoadAssetAtPath<AnimatorController>(path) == null)
                {
                    return path;
                }
            }

            return PlayerBackupPrefix + "extra.controller";
        }

        private static AnimatorState AddState(AnimatorStateMachine sm, string stateName, string clipPath)
        {
            AnimatorState state = sm.AddState(stateName);
            state.motion = AssetDatabase.LoadAssetAtPath<AnimationClip>(clipPath);
            if (state.motion == null)
            {
                Debug.LogWarning("[RougeTask11] Missing clip for " + stateName + ": " + clipPath);
            }
            return state;
        }

        private static void EnsureEnemyLayerWeight()
        {
            AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(EnemyControllerPath);
            if (controller == null)
            {
                Debug.LogError("[RougeTask11] Missing Skeleton.controller.");
                return;
            }

            AnimatorControllerLayer[] layers = controller.layers;
            if (layers.Length > 0)
            {
                layers[0].defaultWeight = 1f;
                controller.layers = layers;
                EditorUtility.SetDirty(controller);
                Debug.Log("[RougeTask11] Skeleton layer weight=" + controller.layers[0].defaultWeight);
            }
        }

        private static void ConfigurePlayerPrefab()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(PlayerPrefabPath);
            if (root == null)
            {
                Debug.LogError("[RougeTask11] Missing Joanna.prefab.");
                return;
            }

            try
            {
                Animator animator = root.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = root.AddComponent<Animator>();
                }

                AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(PlayerControllerPath);
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.updateMode = AnimatorUpdateMode.Normal;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                JoannaPlayer player = root.GetComponent<JoannaPlayer>();
                if (player != null)
                {
                    SerializedObject playerObject = new SerializedObject(player);
                    SerializedProperty animatorProperty = playerObject.FindProperty("animator");
                    if (animatorProperty != null)
                    {
                        animatorProperty.objectReferenceValue = animator;
                        playerObject.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                SetVisualFacingRenderers(root);
                PrefabUtility.SaveAsPrefabAsset(root, PlayerPrefabPath);
                Debug.Log("[RougeTask11] Joanna.prefab configured, controller=" + (controller != null ? controller.name : "null"));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void ConfigureEnemyPrefab()
        {
            GameObject root = PrefabUtility.LoadPrefabContents(EnemyPrefabPath);
            if (root == null)
            {
                Debug.LogError("[RougeTask11] Missing SkeletonEnemy.prefab.");
                return;
            }

            try
            {
                Rigidbody2D body = root.GetComponent<Rigidbody2D>();
                if (body != null)
                {
                    body.constraints = RigidbodyConstraints2D.FreezeRotation;
                }

                Animator animator = root.GetComponent<Animator>();
                if (animator == null)
                {
                    animator = root.AddComponent<Animator>();
                }

                AnimatorController controller = AssetDatabase.LoadAssetAtPath<AnimatorController>(EnemyControllerPath);
                animator.runtimeAnimatorController = controller;
                animator.applyRootMotion = false;
                animator.updateMode = AnimatorUpdateMode.Normal;
                animator.cullingMode = AnimatorCullingMode.AlwaysAnimate;

                EnemyView view = root.GetComponent<EnemyView>();
                if (view != null)
                {
                    SerializedObject viewObject = new SerializedObject(view);
                    SerializedProperty animatorProperty = viewObject.FindProperty("animator");
                    if (animatorProperty != null)
                    {
                        animatorProperty.objectReferenceValue = animator;
                        viewObject.ApplyModifiedPropertiesWithoutUndo();
                    }
                }

                SetVisualFacingRenderers(root);
                PrefabUtility.SaveAsPrefabAsset(root, EnemyPrefabPath);
                Debug.Log("[RougeTask11] SkeletonEnemy.prefab configured, constraints=" + (body != null ? body.constraints.ToString() : "no-body"));
            }
            finally
            {
                PrefabUtility.UnloadPrefabContents(root);
            }
        }

        private static void SetVisualFacingRenderers(GameObject root)
        {
            VisualFacing facing = root.GetComponent<VisualFacing>();
            SpriteRenderer body = root.GetComponent<SpriteRenderer>();
            if (facing == null || body == null)
            {
                Debug.LogWarning("[RougeTask11] VisualFacing/root SpriteRenderer missing on " + root.name);
                return;
            }

            SerializedObject facingObject = new SerializedObject(facing);
            SerializedProperty renderers = facingObject.FindProperty("spriteRenderers");
            if (renderers != null)
            {
                renderers.arraySize = 1;
                renderers.GetArrayElementAtIndex(0).objectReferenceValue = body;
                facingObject.ApplyModifiedPropertiesWithoutUndo();
            }
        }
    }
}
