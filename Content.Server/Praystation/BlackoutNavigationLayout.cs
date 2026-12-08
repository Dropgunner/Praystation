using System.Linq;
using Robust.Shared.Maths;

namespace Content.Server.Praystation;

/// <summary>Private test layouts. The policy sees only adjacent terrain and entities in sight.</summary>
public sealed class BlackoutNavigationLayout
{
    private readonly Dictionary<Vector2i, bool> _tiles = new();
    public IEnumerable<Vector2i> Tiles => _tiles.Keys;
    public Vector2i Start { get; }
    public Vector2i Fixture { get; }

    private BlackoutNavigationLayout(string[] rows)
    {
        for (var y = 0; y < rows.Length; y++)
        for (var x = 0; x < rows[y].Length; x++)
        {
            var cell = new Vector2i(x, rows.Length - 1 - y);
            var tile = rows[y][x];
            _tiles.Add(cell, tile != '#');
            if (tile == 'S')
                Start = cell;
            if (tile == 'F')
                Fixture = cell;
        }
    }

    public bool CanStand(Vector2i cell) => _tiles.GetValueOrDefault(cell);
    public bool HasWall(Vector2i cell) => _tiles.TryGetValue(cell, out var open) && !open;


    public static BlackoutNavigationLayout Create(string name)
    {
        if (TrySeed(name, "generated-", out var seed))
            return Generate(seed, looped: false);
        if (TrySeed(name, "looped-", out seed))
            return Generate(seed, looped: true);
        return new(name switch
        {
            "corner" => ["########", "#S..####", "###.####", "#...F###", "########"],
            "fork" => ["########", "#..#####", "#S...###", "####.###", "#...F###", "########"],
            "zigzag" => ["########", "#S.#####", "##...###", "####.F##", "########"],
            "ring" => ["########", "#S.....#", "#.###..#", "#....F##", "########"],
            "alley" => ["########", "##S...##", "#####.##", "##F...##", "########"],
            _ => throw new ArgumentOutOfRangeException(nameof(name)),
        });
    }

    public static bool IsSupported(string name) =>
        name is "corner" or "fork" or "zigzag" or "ring" or "alley" || TrySeed(name, "generated-", out _) || TrySeed(name, "looped-", out _);

    private static bool TrySeed(string name, string prefix, out int seed)
    {
        seed = 0;
        return name.StartsWith(prefix, StringComparison.Ordinal)
            && int.TryParse(name.AsSpan(prefix.Length), out seed) && seed is >= 1 and <= 999999
            && name == $"{prefix}{seed}";
    }

    private static BlackoutNavigationLayout Generate(int seed, bool looped)
    {
        // Carve a spanning tree over sixteen cells. Every corridor remains physically present,
        // but the model gets only its immediate observations, never this seed or the tree.
        const int size = 4;
        const int width = 2 * size + 1;
        var random = new Random(seed);
        var tiles = new char[width][];
        for (var y = 0; y < width; y++)
        {
            tiles[y] = new char[width];
            Array.Fill(tiles[y], '#');
        }

        static Vector2i World(Vector2i cell) => new(2 * cell.X + 1, 2 * cell.Y + 1);
        void Set(Vector2i tile, char mark) => tiles[width - 1 - tile.Y][tile.X] = mark;
        var root = new Vector2i(random.Next(size), random.Next(size));
        var depth = new Dictionary<Vector2i, int> { [root] = 0 };
        var stack = new Stack<Vector2i>();
        stack.Push(root);
        Set(World(root), '.');
        Vector2i[] directions = [new(0, 1), new(1, 0), new(0, -1), new(-1, 0)];
        while (stack.TryPeek(out var current))
        {
            var adjacent = directions.Where(delta =>
            {
                var cell = current + delta;
                return cell.X >= 0 && cell.X < size && cell.Y >= 0 && cell.Y < size
                    && !depth.ContainsKey(cell);
            }).ToArray();
            if (adjacent.Length == 0)
            {
                stack.Pop();
                continue;
            }

            var movement = adjacent[random.Next(adjacent.Length)];
            var next = current + movement;
            Set(World(current) + movement, '.');
            Set(World(next), '.');
            depth.Add(next, depth[current] + 1);
            stack.Push(next);
        }

        if (looped)
        {
            // Add passages only between adjacent coarse cells currently separated by a wall.
            // Keep the original generator's random stream and distance semantics unchanged.
            var redundantWalls = new List<Vector2i>();
            foreach (var cell in depth.Keys.OrderBy(cell => cell.X).ThenBy(cell => cell.Y))
            {
                foreach (var delta in directions)
                {
                    if (delta.X + delta.Y != 1 || !depth.ContainsKey(cell + delta))
                        continue;
                    var wall = World(cell) + delta;
                    if (tiles[width - 1 - wall.Y][wall.X] == '#')
                        redundantWalls.Add(wall);
                }
            }
            for (var i = 0; i < 3; i++)
            {
                var index = random.Next(redundantWalls.Count);
                Set(redundantWalls[index], '.');
                redundantWalls.RemoveAt(index);
            }

            // The original DFS depths are no longer distances. Measure paths on the
            // finished floor before selecting an equally distant target.
            var distances = new Dictionary<Vector2i, int> { [World(root)] = 0 };
            var queue = new Queue<Vector2i>();
            queue.Enqueue(World(root));
            while (queue.TryDequeue(out var position))
            {
                foreach (var delta in directions)
                {
                    var next = position + delta;
                    if (next.X <= 0 || next.X >= width - 1 || next.Y <= 0 || next.Y >= width - 1
                        || tiles[width - 1 - next.Y][next.X] == '#')
                        continue;
                    if (distances.TryAdd(next, distances[position] + 1))
                        queue.Enqueue(next);
                }
            }
            foreach (var cell in depth.Keys.ToArray())
                depth[cell] = distances[World(cell)] / 2;
        }

        // Four to five cell edges means eight to ten physical tiles to the fixture center.
        // Leave the remaining branches intact as real exploration choices.
        var candidates = depth.Where(pair => pair.Value is 4 or 5
                && Math.Abs(pair.Key.X - root.X) + Math.Abs(pair.Key.Y - root.Y) >= 2)
            .Select(pair => pair.Key).OrderBy(cell => cell.X).ThenBy(cell => cell.Y).ToArray();
        Set(World(root), 'S');
        Set(World(candidates[random.Next(candidates.Length)]), 'F');
        return new(tiles.Select(row => new string(row)).ToArray());
    }
}
