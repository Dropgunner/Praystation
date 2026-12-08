using System.Collections.Generic;
using System.Linq;
using Content.Server.Praystation;
using Robust.Shared.Maths;

namespace Content.IntegrationTests.Tests.Praystation;

public sealed class BlackoutNavigationLayoutTest
{
    [TestCase("generated", 31)]
    [TestCase("looped", 34)]
    public void GeneratedRoomsAreRepeatableReachableAndStartOutOfSight(string family, int expectedFloor)
    {
        Vector2i[] directions = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];
        var fingerprints = new HashSet<string>();
        for (var seed = 1; seed <= 64; seed++)
        {
            var name = $"{family}-{seed}";
            var layout = BlackoutNavigationLayout.Create(name);
            var replay = BlackoutNavigationLayout.Create(name);
            var floor = layout.Tiles.Where(layout.CanStand).ToArray();
            Assert.That(floor, Has.Length.EqualTo(expectedFloor), name);
            Assert.That(floor, Is.EqualTo(replay.Tiles.Where(replay.CanStand).ToArray()), name);
            Assert.That((layout.Start, layout.Fixture), Is.EqualTo((replay.Start, replay.Fixture)), name);
            fingerprints.Add(string.Join(";", floor.Select(tile => $"{tile.X},{tile.Y}")));

            var displacement = layout.Fixture - layout.Start;
            Assert.That(displacement.X * displacement.X + displacement.Y * displacement.Y,
                Is.GreaterThanOrEqualTo(8), name);

            var visited = new Dictionary<Vector2i, int> { [layout.Start] = 0 };
            var queue = new Queue<Vector2i>();
            queue.Enqueue(layout.Start);
            while (queue.TryDequeue(out var position))
            {
                foreach (var direction in directions)
                {
                    var next = position + direction;
                    if (layout.CanStand(next) && visited.TryAdd(next, visited[position] + 1))
                        queue.Enqueue(next);
                }
            }
            Assert.That(visited[layout.Fixture], Is.EqualTo(8).Or.EqualTo(10), name);
            Assert.That(visited.Count, Is.EqualTo(floor.Length), name);
        }
        Assert.That(fingerprints.Count, Is.GreaterThan(32));
    }
}
