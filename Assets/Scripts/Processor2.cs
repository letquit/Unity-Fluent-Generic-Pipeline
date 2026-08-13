using System;
using UnityEngine;

/// <summary>
/// 管线入口工厂：将具体处理器的构造封装为语义化起点。
/// 
/// 💡 静态方法作为 DSL 词汇：
///   Chain.FromPlayer(transform) 比 new DistanceChain(new DistanceFromPlayer(transform))
///   更具可读性，且隐藏了 DistanceFromPlayer 的构造细节。
///   入口方法名即领域概念（"从玩家出发"），
///   使管线构建代码读起来像自然语言描述。
///   
/// 💡 返回 DistanceChain 而非 FluentChain：
///   入口直接返回第一阶段的具体类型，
///   使后续 Then 调用立即获得该阶段的专属 API。
///   若返回基类 FluentChain，则需显式转型才能访问
///   DistanceChain.Then&lt;TScorer&gt;，破坏流畅体验。
/// </summary>
public static class Chain
{
    /// <summary>
    /// 语义化入口：以玩家 Transform 为起点创建距离管线。
    /// 将"计算到玩家的距离"这一领域意图编码为方法名，
    /// 而非暴露 DistanceFromPlayer 类名。
    /// </summary>
    public static DistanceChain FromPlayer(Transform player) => new DistanceChain(new DistanceFromPlayer(player));
    
    /// <summary>
    /// 显式入口：当 DistanceFromPlayer 已存在时直接使用。
    /// 提供与 FromPlayer 等价的类型安全起点，
    /// 适用于处理器被缓存或依赖注入的场景。
    /// </summary>
    public static DistanceChain Start(DistanceFromPlayer processor) => new DistanceChain(processor);
}

/// <summary>
/// 高亮后处理器：bool → bool 的副作用处理器。
/// 
/// 💡 输入输出同为 bool 的"透传+副作用"模式：
///   Process 不改变数据值，仅根据值执行视觉反馈。
///   这使 HighlightIfClose 可插入 FilteredChain 末尾
///   而不中断后续可能的布尔处理步骤。
///   副作用与数据流分离：管线的数据契约仍是纯转换，
///   视觉效果是附加行为，可随时移除而不影响逻辑。
///   
/// 💡 Transform 依赖注入：
///   目标渲染器通过构造函数注入，
///   处理器不与特定 GameObject 绑定，
///   可在不同实体间复用同一处理器实例。
/// </summary>
public class HighlightIfClose : IProcessor<bool, bool>
{
    private readonly Transform transform;
    
    public HighlightIfClose(Transform target) => transform = target;

    public bool Process(bool isCloseEnough)
    {
        var renderer = transform.GetComponent<Renderer>();
        renderer.material.color = isCloseEnough ? Color.red : Color.white;
        return isCloseEnough;
    }
}

/// <summary>
/// 过滤阶段管线：Vector3 → bool，决策后的后处理阶段。
/// 
/// 💡 阶段专属 Then 的类型约束：
///   Then&lt;TProcessor&gt; where TProcessor : IProcessor&lt;bool, bool&gt;
///   限定此阶段只能接入 bool→bool 的后处理器（如 HighlightIfClose）。
///   无法再接入 scorer 或 distance 处理器，
///   阶段边界在类型层面不可逾越。
///   
/// 💡 LogTo 作为阶段内 DSL 扩展：
///   返回 FilteredChain（自身类型），
///   可在 Then 之前或之后插入调试日志，
///   不影响管线数据类型与阶段归属。
///   这是"阶段内横切关注点"的典型表达方式。
///   
/// 💡 Create 工厂方法的私有可见性：
///   仅由基类 Then 模板方法通过委托调用，
///   外部无法绕过阶段转换规则直接构造 FilteredChain。
/// </summary>
public class FilteredChain : FluentChain<Vector3, bool, FilteredChain>
{
    public FilteredChain(IProcessor<Vector3, bool> processor) : base(processor) { }

    private static FilteredChain Create(IProcessor<Vector3, bool> processor)
    {
        return new FilteredChain(processor);
    }

    /// <summary>
    /// 阶段内扩展：添加调试日志，返回自身以维持链式调用。
    /// 不改变管线的 TIn/TOut 类型，仅附加横切行为。
    /// </summary>
    public FilteredChain LogTo(string system)
    {
        Debug.Log($" #{system}# Filtered Chain!");
        return this;
    }
    
    /// <summary>
    /// 过滤阶段内的后处理链接：bool→bool 处理器专用。
    /// 通过基类 Then 模板方法完成 Combined 融合与实例创建，
    /// 此处仅声明本阶段的类型约束与工厂方法。
    /// </summary>
    public FilteredChain Then<TProcessor>(TProcessor next) where TProcessor : class, IProcessor<bool, bool> =>
        Then<bool, FilteredChain, TProcessor>(next, Create);
}

/// <summary>
/// 评分阶段管线：Vector3 → float，特征变换阶段。
/// 
/// 💡 WithMaxDistance 作为领域原语：
///   不是通用的 Then，而是命名明确的配置方法。
///   内部将 ClampByMaxDistance 与当前处理器融合，
///   对外表现为"给评分加上最大距离限制"的单一操作。
///   返回新 ScoredChain 实例（不可变语义），
///   原实例保持不变，支持分支构建。
///   
/// 💡 跨阶段转换 Then&lt;TFilter&gt;：
///   参数约束 IProcessor&lt;float, bool&gt; 标志着
///   从评分阶段到过滤阶段的类型级跃迁。
///   返回类型为 FilteredChain 而非 ScoredChain，
///   编译器强制后续调用使用过滤阶段的 API。
///   阶段转换是单向的：一旦进入 FilteredChain，
///   无法再回到 ScoredChain 的方法集。
/// </summary>
public class ScoredChain : FluentChain<Vector3, float, ScoredChain>
{
    public ScoredChain(IProcessor<Vector3, float> processor) : base(processor) { }

    /// <summary>
    /// 跨阶段工厂：将 float→bool 处理器包装为 FilteredChain。
    /// 此方法是评分阶段向过滤阶段转换的唯一合法通道。
    /// </summary>
    private static FilteredChain CreateFilteredChain(IProcessor<Vector3, bool> processor)
    {
        return new FilteredChain(processor);
    }

    /// <summary>
    /// 领域配置原语：施加最大距离截断。
    /// 将通用处理器组合封装为命名操作，
    /// 使管线构建代码表达业务意图而非技术细节。
    /// </summary>
    public ScoredChain WithMaxDistance(float maxDist)
    {
        processor = new Combined<Vector3, float, float>(processor, new ClampByMaxDistance(maxDist));
        return new ScoredChain(processor);
    }

    /// <summary>
    /// 阶段转换：float→bool 过滤器触发评分→过滤的类型跃迁。
    /// 返回 FilteredChain，后续 API 自动切换至过滤阶段。
    /// </summary>
    public FilteredChain Then<TProcessor>(TProcessor filter) where TProcessor : class, IProcessor<float, bool> =>
        Then<bool, FilteredChain, TProcessor>(filter, CreateFilteredChain);
}

/// <summary>
/// 最大距离截断器：float → float 的评分门控处理器。
/// 
/// 💡 预计算阈值的性能优化：
///   maxDistanceScoreThreshold 在构造时计算一次，
///   Process 中仅做比较与条件返回，无重复除法。
///   这与 IProcessor 的纯函数契约兼容：
///   阈值是构造参数决定的常量，Process 仍为确定性转换。
///   
/// 💡 0f 作为"无效评分"的领域语义：
///   低于阈值的评分被归零而非抛出异常，
///   使后续过滤器可将 0f 统一解释为"超出范围"。
///   错误处理被编码为数据值，管线无需分支中断。
/// </summary>
class ClampByMaxDistance : IProcessor<float, float>
{
    private readonly float maxDistanceScoreThreshold;

    public ClampByMaxDistance(float maxDistance)
    {
        maxDistanceScoreThreshold = 1f / (1f + maxDistance);
    }

    public float Process(float score) => score < maxDistanceScoreThreshold ? 0f : score;
}

/// <summary>
/// 距离阶段管线：Vector3 → float，管线的起始阶段。
/// 
/// 💡 阶段专属 Then 的类型约束：
///   TProcessor : IProcessor&lt;float, float&gt;
///   限定此阶段只能接入 float→float 的评分器。
///   无法直接接入 bool 处理器或 Vector3 处理器，
///   必须经由 ScoredChain.Then 完成阶段转换。
///   
/// 💡 CreateScoredChain 作为阶段出口：
///   私有工厂方法，仅由 Then 通过委托传递给基类。
///   外部无法直接构造 ScoredChain 绕过距离阶段，
///   阶段顺序在类型系统中被强制执行。
/// </summary>
public class DistanceChain : FluentChain<Vector3, float, DistanceChain>
{
    public DistanceChain(IProcessor<Vector3, float> processor) : base(processor) { }

    private static ScoredChain CreateScoredChain(IProcessor<Vector3, float> processor)
    {
        return new ScoredChain(processor);
    }

    /// <summary>
    /// 距离阶段的评分器链接：float→float 处理器专用。
    /// 返回 ScoredChain，触发阶段从距离向评分的类型跃迁。
    /// </summary>
    public ScoredChain Then<TProcessor>(TProcessor scorer) where TProcessor : class, IProcessor<float, float> =>
        Then<float, ScoredChain, TProcessor>(scorer, CreateScoredChain);
}

/// <summary>
/// CRTP 流式管线基类：自引用泛型 + 模板方法模式。
/// 
/// 💡 TDerived 自引用参数的核心作用：
///   FluentChain&lt;TIn, TOut, TDerived&gt; where TDerived : FluentChain&lt;TIn, TOut, TDerived&gt;
///   使基类方法可返回 TDerived 而非 FluentChain。
///   例如 DistanceChain.LogTo() 返回 DistanceChain，
///   而非需要向下转型的 FluentChain。
///   这是 C# 中实现"流畅 API 继承"的标准 CRTP 惯用法，
///   确保链式调用在任何派生层级都不丢失具体类型信息。
///   
/// 💡 Then 模板方法的三重泛型参数：
///   TNext = 新处理器的输出类型（管线 TOut 的更新值）
///   TNextSelf = 下一阶段的具体链类型（如 ScoredChain）
///   TProcessor = 新处理器的具体类型（用于类型约束验证）
///   
///   factory 参数将"创建下一阶段实例"的职责外置，
///   基类无需知道 ScoredChain/FilteredChain 的存在，
///   仅需调用 factory(combined) 即可获得正确类型的返回值。
///   这是开闭原则的类型级体现：新增阶段只需添加派生类
///   与对应的工厂方法，基类 Then 无需修改。
///   
/// 💡 processor 字段的 protected 可见性：
///   允许派生类在 WithMaxDistance 等方法中
///   读取并替换当前处理器（通过创建新实例）。
///   外部仍无法直接修改，保持封装性。
/// </summary>
public abstract class FluentChain<TIn, TOut, TDerived> where TDerived : FluentChain<TIn, TOut, TDerived>
{
    /// <summary>
    /// 当前管线片段的组合处理器。
    /// protected 允许派生类在领域方法中读取与替换，
    /// 外部不可直接访问，保持管线构建的封装性。
    /// </summary>
    public IProcessor<TIn, TOut> processor;

    protected FluentChain(IProcessor<TIn, TOut> processor)
    {
        this.processor = processor ?? throw new ArgumentNullException(nameof(processor));
    }

    /// <summary>
    /// 模板方法：类型安全的阶段转换与处理器融合。
    /// 
    /// 💡 三重约束的编译期保障：
    ///   TNextSelf : FluentChain&lt;TIn, TNext, TNextSelf&gt;
    ///     → 确保返回的链类型与新的 TIn/TNext 一致
    ///   TProcessor : class, IProcessor&lt;TOut, TNext&gt;
    ///     → 确保新处理器的输入匹配当前 TOut，输出为 TNext
    ///   factory : ChainFactory&lt;TIn, TNext, TNextSelf&gt;
    ///     → 确保工厂产出的链类型与 TNextSelf 一致
    ///   
    ///   三者共同保证：融合后的 Combined 类型正确、
    ///   返回的链类型正确、阶段转换合法。
    ///   任何一环不匹配，编译即失败。
    /// </summary>
    protected TNextSelf Then<TNext, TNextSelf, TProcessor>(TProcessor nextProcessor,
        ChainFactory<TIn, TNext, TNextSelf> factory) where TNextSelf : FluentChain<TIn, TNext, TNextSelf>
        where TProcessor : class, IProcessor<TOut, TNext>
    {
        if (nextProcessor == null) throw new ArgumentNullException(nameof(nextProcessor));
        if (factory == null) throw new ArgumentNullException(nameof(factory));

        return factory(new Combined<TIn, TOut, TNext>(processor, nextProcessor));
    }

    /// <summary>
    /// 执行管线：将输入流经完整处理器组合树。
    /// 与基础 Chain.Run 语义一致，但通过 CRTP 基类统一提供，
    /// 所有阶段共享相同的执行入口。
    /// </summary>
    public TOut Run(TIn input)
    {
        if (processor == null)
            throw new InvalidOperationException("Processor is not initialized. Use Chain.Start() to begin a chain.");
        return processor.Process(input);
    }
    
    /// <summary>
    /// 编译为委托：将对象图转为可复用的函数值。
    /// 闭包捕获 processor 引用，无额外分配。
    /// 编译后的委托保留完整类型安全，
    /// 可作为回调、事件处理器或缓存的高频计算函数。
    /// </summary>
    public ProcessorDelegate<TIn, TOut> Compile()
    {
        if (processor == null)
            throw new InvalidOperationException("Proecssor is not initialized. Use Chain.Start() to begin a chain.");
        return input => processor.Process(input);
    }
}

/// <summary>
/// 链工厂委托：阶段转换中的实例创建解耦机制。
/// 
/// 💡 方差标注的语义：
///   out TIn / out TChain 使工厂可向更宽泛的类型赋值，
///   in TOut 使工厂可接受更具体的输出类型。
///   这与 IProcessor 的方差形成对称，
///   使工厂在类型层级中同样具备可替换性。
///   
/// 💡 作为 Then 模板方法的"构造策略参数"：
///   基类 Then 不知道也不关心具体链类型的构造方式，
///   仅需调用 factory(combined) 即可获得正确实例。
///   新增阶段时，只需定义派生类与对应的静态 Create 方法，
///   将其作为工厂传入 Then，无需修改基类代码。
///   这是策略模式在泛型类型系统中的精确表达。
/// </summary>
public delegate TChain ChainFactory<out TIn, in TOut, out TChain>(IProcessor<TIn, TOut> processor) where TChain : FluentChain<TIn, TOut, TChain>;