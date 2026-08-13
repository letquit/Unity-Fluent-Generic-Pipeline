using System;
using UnityEngine;

/// <summary>
/// Unity 集成示例：管线 DSL 的运行时验证与编辑器桥接。
/// 
/// 💡 MonoBehaviour 作为"管线生命周期管理器"：
///   负责在 Start 中构建并编译管线，
///   在 Update 中每帧驱动编译后的委托，
///   通过 SerializeField 将参数暴露至 Inspector。
///   管线本身是纯 C# 对象，不依赖 Unity；
///   Example 是唯一与引擎耦合的薄层。
///   
/// 💡 两条管线共享部分处理器但语义独立：
///   highlightClose 与 shouldAttack 均使用
///   DistanceFromPlayer + DistanceScorer + ThresholdFilter，
///   但各自持有独立的 Combined 树与编译产物。
///   处理器实例可跨管线复用（如无状态的 DistanceScorer），
///   有状态处理器（如 HighlightIfClose）则按需创建。
///   这体现了"可组合性"：相同原语组装出不同行为。
/// </summary>
public class Example : MonoBehaviour
{
    /// <summary>
    /// 编译后的视觉反馈管线：Vector3 → bool。
    /// 
    /// 💡 ProcessorDelegate 作为运行时一等公民：
    ///   不再是 Chain 对象，而是轻量级委托。
    ///   Invoke 调用路径上无虚分发、无集合遍历，
    ///   仅 Combined.Process 展开的直接方法调用序列。
    ///   适合 Update 中的高频执行。
    ///   
    /// 💡 可空声明的防御性语义：
    ///   ?.Invoke 防止 Start 未完成或异常时 Update 崩溃。
    ///   在热重载或异步初始化场景中提供安全降级。
    /// </summary>
    private ProcessorDelegate<Vector3, bool> highlightClose;
    
    /// <summary>
    /// 编译后的攻击决策管线：Vector3 → bool。
    /// 与 highlightClose 共享前段处理器，
    /// 但叠加了 WithMaxDistance 截断与 LogTo 调试输出，
    /// 形成独立的决策逻辑分支。
    /// </summary>
    private ProcessorDelegate<Vector3, bool> shouldAttack;
    
    /// <summary>
    /// Inspector 可调阈值：被 ThresholdFilter lambda 闭包捕获。
    /// 
    /// 💡 [Range] + [SerializeField] 的编辑器集成：
    ///   Range 限制滑块范围，防止无效值；
    ///   SerializeField 使私有字段在 Inspector 中可见。
    ///   修改后无需重新构建管线：lambda 捕获的是
    ///   this.distanceThreshold 的引用，
    ///   每帧 Evaluate 时读取最新值。
    ///   这是"运行时可调参"与"编译期类型安全"的共存：
    ///   管线拓扑在 Start 中冻结，参数值在每帧动态读取。
    /// </summary>
    [Range(0.01f, 1f), SerializeField] private float distanceThreshold = 0.1f;
    
    /// <summary>
    /// 外部目标 Transform：由 Inspector 赋值或代码设置。
    /// 作为 highlightClose 管线的输入源，
    /// 使管线行为与世界空间中的具体实体绑定。
    /// </summary>
    public Transform target;

    /// <summary>
    /// 帧循环驱动：每帧执行编译后的视觉反馈管线。
    /// 
    /// 💡 ?.Invoke 的安全调用模式：
    ///   若 highlightClose 为 null（Start 未执行或失败），
    ///   表达式短路求值，不抛出 NullReferenceException。
    ///   这在 Unity 的热重载、域重载或协程中断场景中
    ///   提供了优雅的降级行为。
    ///   
    /// 💡 target.position 作为管线输入：
    ///   将 Unity 世界坐标无缝注入纯 C# 管线，
    ///   适配器职责仅限于此单一数据提取点。
    /// </summary>
    private void Update() => highlightClose?.Invoke(target.position);
    
    /// <summary>
    /// 管线构建与编译：在生命周期起点完成全部组装。
    /// 
    /// 💡 三条管线的对比展示：
    ///   1. highlightClose: FluentChain DSL，含副作用处理器
    ///   2. shouldAttack: FluentChain DSL，含阶段扩展与日志
    ///   3. simpleChain: 基础 Chain&lt;TIn,TOut&gt;，最小化用法
    ///   
    ///   三者共享 DistanceFromPlayer/DistanceScorer/ThresholdFilter，
    ///   证明处理器的可复用性与管线的可组合性。
    ///   
    /// 💡 Compile() 的时机选择：
    ///   在 Start 中一次性编译，而非每帧重建。
    ///   Combined 树在编译后被闭包捕获，
    ///   委托与原始管线共享同一处理器实例，
    ///   无额外内存分配。
    ///   编译产物是只读的，可安全并发调用。
    /// </summary>
    private void Start()
    {
        // 管线 1：距离驱动的高亮反馈
        // DistanceFromPlayer → DistanceScorer → ThresholdFilter → HighlightIfClose
        // 最终类型：Vector3 → bool，Compile 为 ProcessorDelegate
        highlightClose = Chain.Start(new DistanceFromPlayer(transform))
            .Then(new DistanceScorer())           // Vector3→float → float→float = Vector3→float
            .Then(new ThresholdFilter(() => distanceThreshold)) // float→bool
            .Then(new HighlightIfClose(transform)) // bool→bool（副作用透传）
            .Compile();
        
        // 管线 2：带截断与日志的攻击决策
        // DistanceFromPlayer → DistanceScorer → ClampByMaxDistance → ThresholdFilter → LogTo×2
        // WithMaxDistance 是 ScoredChain 的阶段专属扩展，
        // LogTo 是 FilteredChain 的阶段内横切操作，
        // 两者均返回正确的阶段类型以维持链式调用。
        shouldAttack = Chain.Start(new DistanceFromPlayer(transform))
            .Then(new DistanceScorer())
            .WithMaxDistance(15f)                 // ScoredChain 领域原语：施加距离截断
            .Then(new ThresholdFilter(() => distanceThreshold)) // 跨阶段：ScoredChain → FilteredChain
            .LogTo("Score")                       // FilteredChain 阶段内扩展
            .LogTo("Proximity")                   // 可多次插入，不影响数据类型
            .Compile();

        // 即时验证：手动触发一次决策管线
        bool result = shouldAttack.Invoke(new Vector3(25, 0, 0));
        Debug.Log($"Should attack at (25, 0, 0)? {result}");
        
        // 管线 3：基础泛型 Chain 的最小化用法
        // 不使用 FluentChain DSL，直接使用 Chain&lt;TIn,TOut&gt;.Start
        // 适用于无需阶段扩展、仅需线性组合的简单场景
        ProcessorDelegate<Vector3, bool> simpleChain = Chain<Vector3, float>.Start(new DistanceFromPlayer(transform))
            .Then(new DistanceScorer())
            .Then(new ThresholdFilter(() => distanceThreshold))
            .Compile();
    }
}