namespace Arch.System;

/// <summary>
///     Marks a method to generate a high performance query for it. 
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Method)]
public class QueryAttribute : global::System.Attribute
{
    /// <summary>
    /// If set to true, Query will be run in parallel.
    /// The method must be static, and its <see cref="DataAttribute"/> parameters are copied into the job, so they can not be passed by reference.
    /// </summary>
    public bool Parallel { get; set; }

    /// <summary>
    /// The <see cref="SystemPhase"/> in which the generated system runs this query automatically.
    /// </summary>
    public SystemPhase Phase { get; set; } = SystemPhase.Update;

    /// <summary>
    /// The order in which the queries of one <see cref="Phase"/> run, lower values run first.
    /// Queries with the same order run in the order they are declared in.
    /// </summary>
    public int Order { get; set; }

    /// <summary>
    /// If set to false the query is only generated and never run automatically, call its generated method yourself.
    /// </summary>
    public bool AutoRun { get; set; } = true;
}

/// <summary>
///     Marks a parameter as "data". This will be taken into account during source generation and will still be passed as a parameter in the query method.
///     Is not treated as an entity component.
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Parameter)]
public class DataAttribute : global::System.Attribute
{
}

/// <summary>
///     Defines a set of components each entity requires. 
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]
public class AllAttribute : global::System.Attribute
{
    /// <summary>
    /// The types of the component.
    /// </summary>
    public Type[] ComponentTypes { get; }

    /// <summary>
    /// Constructs an All attribute with the specified component types.
    /// </summary>
    /// <param name="componentTypes">The types of the components that should be present.</param>
    public AllAttribute(params Type[] componentTypes)
    {
        ComponentTypes = componentTypes;
    }
}

/// <summary>
///     Defines a set of components each entity requires any from. 
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]
public class AnyAttribute : global::System.Attribute
{
    /// <summary>
    /// The types of the component.
    /// </summary>
    public Type[] ComponentTypes { get; }

    /// <summary>
    /// Constructs an Any attribute with the specified component types.
    /// </summary>
    /// <param name="componentTypes">The types of the components that can be present.</param>
    public AnyAttribute(params Type[] componentTypes)
    {
        ComponentTypes = componentTypes;
    }
}

/// <summary>
///     Defines a set of components none of the entities should have. 
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]
public class NoneAttribute : global::System.Attribute
{

    /// <summary>
    /// The types of the component.
    /// </summary>
    public Type[] ComponentTypes { get; }

    /// <summary>
    /// Constructs a None attribute with the specified component types.
    /// </summary>
    /// <param name="componentTypes">The types of the components that should not be present.</param>
    public NoneAttribute(params Type[] componentTypes)
    {
        ComponentTypes = componentTypes;
    }
}

/// <summary>
///     Defines an exclusive set of components an entity should have. 
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Method, AllowMultiple = true)]
public class ExclusiveAttribute : global::System.Attribute
{
    /// <summary>
    /// The types of the component.
    /// </summary>
    public Type[] ComponentTypes { get; }

    /// <summary>
    /// Constructs an exclusive attribute with the specified component types.
    /// </summary>
    /// <param name="componentTypes">The types of the components that should be present exclusively.</param>
    public ExclusiveAttribute(params Type[] componentTypes)
    {
        ComponentTypes = componentTypes;
    }
}

/// <summary>
///     Orders a system after another one inside a <see cref="Group{T}"/>.
///     The other system is matched by type, derived types match as well. Types that are not part of the group are ignored.
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public class UpdateAfterAttribute : global::System.Attribute
{
    /// <summary>
    /// The type of the system this system runs after.
    /// </summary>
    public Type SystemType { get; }

    /// <summary>
    /// Constructs an attribute that orders the annotated system after <paramref name="systemType"/>.
    /// </summary>
    /// <param name="systemType">The type of the system this system runs after.</param>
    public UpdateAfterAttribute(Type systemType)
    {
        SystemType = systemType;
    }
}

/// <summary>
///     Orders a system before another one inside a <see cref="Group{T}"/>.
///     The other system is matched by type, derived types match as well. Types that are not part of the group are ignored.
/// </summary>
[global::System.AttributeUsage(global::System.AttributeTargets.Class, AllowMultiple = true, Inherited = false)]
public class UpdateBeforeAttribute : global::System.Attribute
{
    /// <summary>
    /// The type of the system this system runs before.
    /// </summary>
    public Type SystemType { get; }

    /// <summary>
    /// Constructs an attribute that orders the annotated system before <paramref name="systemType"/>.
    /// </summary>
    /// <param name="systemType">The type of the system this system runs before.</param>
    public UpdateBeforeAttribute(Type systemType)
    {
        SystemType = systemType;
    }
}
