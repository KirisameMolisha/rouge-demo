using System.Collections;
using UnityEngine;

/// <summary>
/// ▸ 模块：HurtFeedback（受击反馈 —— 玩家与敌人"共用的那张脸"）
///   是什么：把"挨打时看得见的那部分"收成一个共用组件——①受击闪色 ②无敌期闪烁。
///           玩家与敌人共用同一套实现（M2.5 时这套只长在敌人身上；A1 抽出来，不再各写一份）。
///   管什么：外观颜色 / 透明度的编排——谁在什么时候把角色画成什么色；两种效果"并存不打架"的合成规则。
///   不管什么：血量、无敌时长、受击打断、死亡判定（逻辑层各自负责）；什么时候该播（由逻辑侧调用）。
///           死亡表现＝死亡动画（玩家）／缩小消失（敌人），都不由本组件承担。
///   依赖组件：SpriteRenderer（本物体上；没有就静默不做表现，不报错）。
///   目录归属：Battle 场景 → Combat 战斗系统 → 战斗规则框架（A1 建立）。
///   怎么用（逻辑侧三句）：受击时 PlayHurtFlash() / 进入无敌时 PlayInvincibleBlink(时长) / 死亡时 ResetNow()（清掉效果、给死亡表现让位）。
///   ⚠️ 颜色口径备忘：SpriteRenderer.color 是**乘算底色**，底色本就是白——
///      所以"受击色不能用白色"（设白 = 没变化、肉眼看不见）；受击色默认偏红橙。
/// </summary>
[DisallowMultipleComponent]
public class HurtFeedback : MonoBehaviour
{
    #region ▸ 策划调参区（数值全部可在这里调）
    [Header("★★策划调参★★：受击闪色")]
    [Tooltip("受击闪色的持续时间（秒）。调小=一闪而过，调大=闪得更久更明显")]
    [SerializeField] private float flashDuration = 0.08f;

    [Tooltip("受击时闪出的颜色。默认偏红橙——不能用白色（底色本来就是白，闪白 = 没变化、看不见）")]
    [SerializeField] private Color flashColor = new Color(1f, 0.5f, 0.4f, 1f);

    [Header("★★策划调参★★：无敌闪烁（挨打后免疫期间的可见提示）")]
    [Tooltip("闪烁间隔（秒）：每格时间在'亮/暗'之间切一次。调小=闪得急，调大=闪得缓")]
    [SerializeField] private float blinkInterval = 0.08f;

    [Tooltip("闪到多暗（透明度下限，0~1）。1 = 完全不闪（看不出无敌）；越小闪得越狠")]
    [Range(0f, 1f)]
    [SerializeField] private float blinkMinAlpha = 0.35f;

    #endregion

    #region ▸ 模块初始化
    private SpriteRenderer spriteRenderer;
    private Color baseColor = Color.white;  // 原始颜色：一切效果都以它为底（Awake 抓一次）
    private bool flashActive;               // 受击闪色是否生效中
    private float blinkFactor = 1f;         // 闪烁的透明度系数（1 = 不闪，blinkMinAlpha = 闪到最暗）
    private Coroutine flashRoutine;
    private Coroutine blinkRoutine;

    /// ▸ 功能点：Awake（缓存渲染器与原始颜色）
    ///   是什么：抓住本物体上的 SpriteRenderer，并记下它的原始颜色——后面所有效果都从"原始色"出发计算。
    ///   进入条件：进入 Play 时由 Unity 自动调用一次。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：只碰 SpriteRenderer；不通知任何人（纯表现组件）。
    ///   在本模块中的作用：把"基准色"定下来，避免效果互相叠加后越画越偏。
    private void Awake()
    {
        spriteRenderer = GetComponent<SpriteRenderer>();
        if (spriteRenderer != null)
        {
            baseColor = spriteRenderer.color;
        }
    }
    #endregion

    #region ▸ 功能点：PlayHurtFlash（受击闪色）
    /// ▸ 功能点：PlayHurtFlash（闪一下受击色）
    ///   是什么：把外观切成受击色，到时间自动还原；连续受击会打断上一次、重新计时。
    ///   进入条件：实体受到有效伤害后（子类在 OnDamaged 里调用）。
    ///   退出条件：flashDuration 秒后自动还原（或被下一次受击打断重来）。
    ///   与其他模块的互动：只改颜色；与"无敌闪烁"可并存（颜色取闪色、透明度取闪烁系数）。
    ///   在本模块中的作用：最直接的"打中了"反馈——没有它，扣血只有数字变化、肉眼看不出来。
    public void PlayHurtFlash()
    {
        if (spriteRenderer == null)
        {
            return;
        }
        if (flashRoutine != null)
        {
            StopCoroutine(flashRoutine); // 连击时打断上一次闪烁，重新计时（否则会提前还原颜色）
        }
        flashRoutine = StartCoroutine(FlashRoutine());
    }
    #endregion

    #region ▸ 功能点：PlayInvincibleBlink（无敌期闪烁提示）
    /// ▸ 功能点：PlayInvincibleBlink（无敌期间一直闪）
    ///   是什么：在给定时间内让角色在"正常 / 半透明"之间持续切换——告诉玩家"我还在无敌中"。
    ///   进入条件：实体挨打、开启无敌窗时（子类在 OnDamaged 里调用，时长传 InvincibleDuration）。
    ///   退出条件：时长走完自动恢复正常透明度。
    ///   与其他模块的互动：只改透明度；颜色部分可能与受击闪色叠加（各管各的通道，不打架）。
    ///   在本模块中的作用：把"看不见的免疫时间"变成"看得见的提示"——否则玩家不知道自己还在无敌中。
    public void PlayInvincibleBlink(float duration)
    {
        if (spriteRenderer == null || duration <= 0f)
        {
            return;
        }
        if (blinkRoutine != null)
        {
            StopCoroutine(blinkRoutine);
        }
        blinkRoutine = StartCoroutine(BlinkRoutine(duration));
    }
    #endregion

    #region ▸ 功能点：ResetNow（立刻恢复原始外观）
    /// ▸ 功能点：ResetNow（清掉所有效果、恢复原始颜色）
    ///   是什么：停掉全部效果协程，把颜色与透明度重置回原始值。
    ///   进入条件：死亡表现开始时（玩家 / 敌人都在死亡流程里调用——"若死在闪烁中途，先把颜色还原"，
    ///             沿用 M2.5 的既有行为）。
    ///   退出条件：一次性动作。
    ///   与其他模块的互动：只碰自己的 SpriteRenderer。
    ///   在本模块中的作用：保证"效果不会泄漏到死亡表现之后"。
    public void ResetNow()
    {
        if (flashRoutine != null) { StopCoroutine(flashRoutine); flashRoutine = null; }
        if (blinkRoutine != null) { StopCoroutine(blinkRoutine); blinkRoutine = null; }
        flashActive = false;
        blinkFactor = 1f;
        Apply();
    }
    #endregion

    #region ▸ 合成与协程（本模块内部）
    /// ▸ 功能点：Apply（把三种效果合成为最终颜色）
    ///   是什么：一次算出"这一帧角色该画成什么色"——颜色通道（受击闪色 > 原始色）与
    ///           透明度通道（基础透明度 × 闪烁系数）分开算，所以"闪色 + 闪烁"可以同时生效、互不打架。
    ///   进入条件：任一效果的状态发生变化时（协程里）调用。
    ///   退出条件：只写渲染器颜色。
    ///   在本模块中的作用：**统一出口**——三种效果各自改状态，最终颜色只有这一个地方算，不会互相覆盖。
    private void Apply()
    {
        if (spriteRenderer == null)
        {
            return;
        }
        Color c = flashActive ? flashColor : baseColor;   // ①颜色：受击闪色覆盖原始色
        c.a = baseColor.a * blinkFactor;                  // ②透明度：闪烁只动这一条通道
        spriteRenderer.color = c;
    }

    /// ▸ 功能点：FlashRoutine（受击闪色协程）
    ///   是什么：切到闪色 → 等 flashDuration 秒 → 还原。
    private IEnumerator FlashRoutine()
    {
        flashActive = true;
        Apply();
        yield return new WaitForSeconds(flashDuration);
        flashActive = false;
        Apply();
        flashRoutine = null;
    }

    /// ▸ 功能点：BlinkRoutine（无敌闪烁协程）
    ///   是什么：在 duration 秒内，每 blinkInterval 秒在"正常 / 变暗"之间切换一次，走完恢复正常。
    private IEnumerator BlinkRoutine(float duration)
    {
        float end = Time.time + duration;
        bool dim = false;
        while (Time.time < end)
        {
            dim = !dim;
            blinkFactor = dim ? blinkMinAlpha : 1f;
            Apply();
            yield return new WaitForSeconds(blinkInterval);
        }
        blinkFactor = 1f;
        Apply();
        blinkRoutine = null;
    }

    #endregion
}
