namespace AwesomeSorter.Core;

internal sealed class MergeTournament
{
    private readonly bool[] _active;
    private readonly Comparison<int> _comparison;
    private readonly int _leafBase;
    private readonly int[] _tree;

    public MergeTournament(int leafCount, Comparison<int> comparison)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(leafCount);
        _comparison = comparison ?? throw new ArgumentNullException(nameof(comparison));
        _active = new bool[leafCount];
        _leafBase = 1;
        while (_leafBase < leafCount)
        {
            _leafBase <<= 1;
        }

        _tree = new int[_leafBase * 2];
        Array.Fill(_tree, -1);
    }

    public int Winner => _tree.Length == 0 ? -1 : _tree[1];

    public void SetActive(int index, bool active)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_active.Length);
        _active[index] = active;
    }

    public void Build()
    {
        for (int index = 0; index < _leafBase; index++)
        {
            _tree[_leafBase + index] = index < _active.Length && _active[index] ? index : -1;
        }

        for (int node = _leafBase - 1; node > 0; node--)
        {
            _tree[node] = Select(_tree[node * 2], _tree[(node * 2) + 1]);
        }
    }

    public void Replay(int index)
    {
        ArgumentOutOfRangeException.ThrowIfGreaterThanOrEqual((uint)index, (uint)_active.Length);
        int node = _leafBase + index;
        _tree[node] = _active[index] ? index : -1;
        while ((node >>= 1) > 0)
        {
            _tree[node] = Select(_tree[node * 2], _tree[(node * 2) + 1]);
        }
    }

    private int Select(int left, int right)
    {
        if (left < 0)
        {
            return right;
        }

        if (right < 0)
        {
            return left;
        }

        return _comparison(left, right) <= 0 ? left : right;
    }
}
