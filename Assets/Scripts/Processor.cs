using System;
using UnityEngine;

/// <summary>
/// 处理器接口：可组合管线的最小类型契约单元。
/// 
/// 💡 in/out 方差标注的语义：
///   in TIn 使 IProcessor&lt;BaseType, TOut&gt; 可赋值给
///   IProcessor&lt;DerivedType, TOut&gt;（逆变），
///   允许接受更宽泛输入的处理器替代要求更具体输入的槽位；
///   out TOut 使 IProcessor&lt;TIn, DerivedType&gt; 可赋值给
///   IProcessor&lt;TIn, BaseType&gt;（协变），
///   允许产出更具体结果的处理器填充期望更宽泛产出的位置。
///   方差使处理器在类型层级中自然可替换，
///   无需额外适配器即可参与异构管线组合。
/// </summary>
public interface IProcessor<in TIn, out TOut>
{
    /// <summary>
    /// 纯转换契约：输入 → 输出，无副作用承诺。
    /// 实现应为确定性函数，相同输入始终产生相同输出，
    /// 使管线可缓存、可测试、可并行执行。
    /// </summary>
    TOut Process(TIn input);
}

/// <summary>
/// 处理器委托：管线的编译产物与轻量级替代形式。
/// 
/// 💡 与 IProcessor 的对偶关系：
///   IProcessor 是对象形式的处理器，支持组合、存储、序列化；
///   ProcessorDelegate 是函数形式的处理器，支持内联、闭包捕获、
///   与 LINQ/事件系统的无缝集成。
///   Chain.Compile() 提供从对象形式到函数形式的零损耗转换，
///   使同一管线既可在构建期以面向对象方式组装，
///   又可在运行期以函数式风格高频调用。
/// </summary>
public delegate TOut ProcessorDelegate<in TIn, out TOut>(TIn input);

/// <summary>
/// 类型安全管线构建器：流式 API + 编译期链接验证。
/// 
/// 💡 泛型参数 TIn/TOut 作为"类型级状态机"：
///   Chain&lt;Vector3, float&gt; 表示"已构建的管线片段
///   接受 Vector3、产出 float"。
///   Then&lt;TNext&gt; 返回 Chain&lt;TIn, TNext&gt;，
///   将管线的输出类型在类型层面更新为 TNext，
///   同时要求传入的 next 处理器输入类型为当前 TOut。
///   这一约束在编译期检查：若类型不匹配，
///   Then 调用直接报错，无法构建非法管线。
///   
/// 💡 私有构造函数 + Start 工厂方法：
///   强制所有管线通过 Start 创建，确保入口处理器显式声明。
///   禁止 new Chain() 防止未初始化实例进入管线图。
///   Start 的参数类型决定了整条管线的 TIn，
///   后续 Then 链仅能扩展 TOut，TIn 全程不可变。
/// </summary>
class Chain<TIn, TOut>
{
    /// <summary>
    /// 当前管线片段的组合处理器。
    /// 可能是单一处理器，也可能是 Combined 嵌套树。
    /// readonly 保证构建后管线拓扑不可变，
    /// Run/Compile 可安全并发调用。
    /// </summary>
    private readonly IProcessor<TIn, TOut> processor;

    /// <summary>
    /// 私有构造：仅由 Start 和 Then 内部调用。
    /// 外部无法绕过工厂方法创建不完整管线。
    /// </summary>
    Chain(IProcessor<TIn, TOut> processor)
    {
        this.processor = processor;
    }

    /// <summary>
    /// 管线起点：声明输入类型并锚定首处理器。
    /// 返回的 Chain&lt;TIn, TOut&gt; 携带完整的类型信息，
    /// 后续 Then 调用以此为基础进行类型推导与验证。
    /// </summary>
    public static Chain<TIn, TOut> Start(IProcessor<TIn, TOut> processor)
    {
        return new Chain<TIn, TOut>(processor);
    }

    /// <summary>
    /// 类型安全链接：编译期验证 + 类型级状态转移。
    /// 
    /// 💡 参数约束 IProcessor&lt;TOut, TNext&gt; 的关键作用：
    ///   next 的输入类型必须精确等于当前管线的输出类型 TOut，
    ///   这是编译期类型安全的唯一保障点。
    ///   若尝试 .Then(new ThresholdFilter(...)) 而当前 TOut 非 float，
    ///   编译器立即报错，无需运行时检查。
    ///   
    /// 💡 返回值 Chain&lt;TIn, TNext&gt; 的类型转移：
    ///   TIn 保持不变（管线起点不可变），
    ///   TOut 更新为 TNext（管线终点前移）。
    ///   每次 Then 都在类型层面"消费"了上一个 TOut，
    ///   "生产"了新的 TNext，形成类型级的数据流追踪。
    ///   
    /// 💡 Combined 的惰性构造：
    ///   新处理器与现有处理器在此刻融合为单一 IProcessor，
    ///   而非延迟到 Run 时才遍历列表。
    ///   这使管线在构建完成后成为不可变的组合对象，
    ///   Run 调用路径上无集合遍历、无虚分发链，
    ///   仅有 Combined.Process 中的直接方法调用序列。
    /// </summary>
    public Chain<TIn, TNext> Then<TNext>(IProcessor<TOut, TNext> next)
    {
        var combinded = new Combined<TIn, TOut, TNext>(processor, next);
        return new Chain<TIn, TNext>(combinded);
    }
    
    /// <summary>
    /// 执行管线：将输入流经完整处理器组合树。
    /// 由于 Combined 已将多步融合为单一 Process 调用，
    /// 此处仅一次接口调用即触发整条管线，
    /// 无循环、无分配、无中间集合。
    /// </summary>
    public TOut Run(TIn input) => processor.Process(input);
    
    /// <summary>
    /// 编译为委托：将对象图转为可复用的函数值。
    /// 
    /// 💡 闭包捕获 processor 引用：
    ///   lambda 捕获的是 readonly 字段，
    ///   生成的委托与原始管线共享同一处理器实例，
    ///   无额外内存分配。
    ///   编译后的委托可作为回调、事件处理器、
    ///   LINQ 选择器或缓存的高频计算函数使用，
    ///   保留原始管线的全部类型安全与组合语义。
    /// </summary>
    public ProcessorDelegate<TIn, TOut> Compile() => input => processor.Process(input);
}

/// <summary>
/// 组合处理器：类型层面的函数复合算子。
/// 
/// 💡 三参数泛型的角色分工：
///   A = 组合体的输入类型（= first 的输入）
///   B = 中间类型（= first 的输出 = second 的输入）
///   C = 组合体的输出类型（= second 的输出）
///   B 在公共接口 IProcessor&lt;A, C&gt; 中被完全擦除，
///   外部使用者看不到中间类型，仅感知 A→C 的原子转换。
///   这是"类型级封装"：中间数据格式是实现细节，
///   不构成组合体对外契约的一部分。
///   
/// 💡 Process 中的直接调用序列：
///   second.Process(first.Process(input)) 是两次直接方法调用，
///   无虚分发（若 first/second 为密封类则 JIT 可内联），
///   无集合索引，无分支预测失败。
///   嵌套 Combined 形成二叉树结构，
///   N 步管线的 Process 展开为 N 次连续调用，
///   缓存友好且分支预测器易于学习模式。
/// </summary>
class Combined<A, B, C> : IProcessor<A, C>
{
    private readonly IProcessor<A, B> first;
    private readonly IProcessor<B, C> second;

    public Combined(IProcessor<A, B> first, IProcessor<B, C> second)
    {
        this.first = first;
        this.second = second;
    }

    /// <summary>
    /// 函数复合的执行体：first 的输出直接流入 second 的输入。
    /// B 类型在此处作为编译期粘合剂存在，
    /// 运行时仅表现为栈上的临时值传递，无堆分配。
    /// </summary>
    public C Process(A input) => second.Process(first.Process(input));
}

/// <summary>
/// 阈值过滤器：float → bool 的决策边界处理器。
/// 
/// 💡 Func&lt;float&gt; 而非固定阈值的设计意图：
///   阈值来源可以是配置、动画曲线、网络同步值或
///   其他处理器的运行时输出。
///   延迟求值使同一 ThresholdFilter 实例在不同上下文中
///   表现出不同的过滤行为，无需重建管线。
///   这与 IProcessor 的纯转换契约兼容：
///   getThreshold 本身是无参纯函数（或被视为环境常量），
///   Process 的整体行为仍由输入 score 和环境共同决定。
/// </summary>
public class ThresholdFilter : IProcessor<float, bool>
{
    private readonly Func<float> getThreshold;

    public ThresholdFilter(Func<float> getThreshold)
    {
        this.getThreshold = getThreshold;
    }

    public bool Process(float score) => score >= getThreshold();
}

/// <summary>
/// 距离评分器：float → float 的非线性映射处理器。
/// 
/// 💡 1/(d+1) 公式的类型安全封装：
///   输入输出均为 float，可无缝嵌入任何 float→float 管线段。
///   +1 避免除零，同时使零距离得分为 1.0（归一化最大值）。
///   作为纯数学处理器，无外部依赖，可独立单元测试，
///   是"可组合游戏逻辑"中原子计算单元的典范。
/// </summary>
public class DistanceScorer : IProcessor<float, float>
{
    public float Process(float distance) => 1f / (distance + 1f);
}

/// <summary>
/// 玩家距离计算器：Vector3 → float 的世界空间处理器。
/// 
/// 💡 Transform 依赖注入而非全局引用：
///   player 通过构造函数注入，使处理器不与特定场景绑定。
///   同一 DistanceFromPlayer 类可用于不同玩家、NPC 或摄像机，
///   仅需更换注入的 Transform。
///   这是"可组合性"的前提：处理器不假设自身运行环境，
///   所有外部依赖显式声明于构造函数签名中，
///   管线组装时依赖关系一目了然。
///   
/// 💡 Vector3 → float 的类型收缩：
///   将三维空间信息压缩为标量距离，
///   后续处理器仅需处理一维数值。
///   这种类型收缩是管线设计的常见模式：
///   早期阶段提取特征（Vector3→float），
///   中期阶段变换特征（float→float），
///   后期阶段做出决策（float→bool）。
///   每个阶段的类型变化在 Chain.Then 中被编译期验证，
///   确保特征提取的输出能被变换阶段正确消费。
/// </summary>
public class DistanceFromPlayer : IProcessor<Vector3, float>
{
    private readonly Transform player;

    public DistanceFromPlayer(Transform player)
    {
        this.player = player;
    }

    public float Process(Vector3 point) => Vector3.Distance(player.position, point);
}