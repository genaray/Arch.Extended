using Arch.Core;
using Arch.Core.Extensions;
using Arch.Core.Utils;
using Microsoft.Xna.Framework;
using Microsoft.Xna.Framework.Graphics;

namespace Arch.Extended;

/// <summary>
///     The entity spawner creates and destroys the entities of the sample.
///     Everything it does changes the structure of the world, so it must be called while no system runs.
/// </summary>
public sealed class EntitySpawner
{
    private const float MaximumSpeed = 0.25f;
    private const float TemporaryLifetimeSeconds = 10f;

    private readonly World _world;
    private readonly Texture2D _texture;
    private readonly Rectangle _bounds;
    private readonly Random _random;

    /// <summary>
    ///     Creates an <see cref="EntitySpawner"/> instance.
    /// </summary>
    /// <param name="world">The <see cref="World"/> the entities are created in.</param>
    /// <param name="texture">The <see cref="Texture2D"/> all sprites use.</param>
    /// <param name="bounds">The <see cref="Rectangle"/> the entities spawn in.</param>
    /// <param name="random">The <see cref="Random"/> used for positions, velocities and colors.</param>
    public EntitySpawner(World world, Texture2D texture, Rectangle bounds, Random random)
    {
        _world = world;
        _texture = texture;
        _bounds = bounds;
        _random = random;
    }

    /// <summary>
    ///     Creates entities that live until they are destroyed.
    /// </summary>
    /// <param name="amount">How many entities are created.</param>
    public void SpawnPermanent(int amount)
    {
        for (var index = 0; index < amount; index++)
        {
            _world.Create(CreatePosition(), CreateVelocity(), CreateSprite());
        }
    }

    /// <summary>
    ///     Creates many entities at once which destroy themselves after a few seconds, see <see cref="LifetimeSystem"/>.
    /// </summary>
    /// <param name="amount">How many entities are created.</param>
    public void SpawnTemporary(int amount)
    {
        // Creating in bulk is much faster than creating one by one, the components are set afterwards.
        Span<Entity> entities = stackalloc Entity[amount];
        var signature = new Signature(typeof(Position), typeof(Velocity), typeof(Sprite), typeof(Lifetime));
        _world.Create(entities, in signature, amount);

        foreach (var entity in entities)
        {
            entity.Set(CreatePosition(), CreateVelocity(), CreateSprite(), new Lifetime(TemporaryLifetimeSeconds));
        }
    }

    /// <summary>
    ///     Destroys up to <paramref name="amount"/> random entities.
    /// </summary>
    /// <param name="amount">The maximum amount of entities to destroy.</param>
    public void DestroyRandom(int amount)
    {
        var entities = new Entity[_world.Size];
        _world.GetEntities(new QueryDescription(), entities.AsSpan());

        for (var index = 0; index < Math.Min(amount, entities.Length); index++)
        {
            var entity = entities[_random.Next(entities.Length)];
            if (_world.IsAlive(entity))
            {
                _world.Destroy(entity);
            }
        }
    }

    /// <summary>
    ///     Gives all entities without a velocity a random one, so they start moving.
    /// </summary>
    public void StartMovement()
    {
        var withoutVelocity = new QueryDescription().WithNone<Velocity>();
        _world.Add(in withoutVelocity, CreateVelocity());
    }

    /// <summary>
    ///     Removes the velocity of all entities, so they stop moving.
    /// </summary>
    public void StopMovement()
    {
        var withVelocity = new QueryDescription().WithAll<Velocity>();
        _world.Remove<Velocity>(in withVelocity);
    }

    private Position CreatePosition() => new() { Vector2 = _random.NextVector2(_bounds) };

    private Velocity CreateVelocity() => new() { Vector2 = _random.NextVector2(-MaximumSpeed, MaximumSpeed) };

    private Sprite CreateSprite() => new() { Texture2D = _texture, Color = _random.NextColor() };
}
