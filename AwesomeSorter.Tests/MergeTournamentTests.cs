using AwesomeSorter.Core;
using FluentAssertions;

namespace AwesomeSorter.Tests;

public sealed class MergeTournamentTests
{
    [Fact]
    public void Replay_updates_winner_and_removes_exhausted_leaves()
    {
        int[] values = [30, 10, 20];
        MergeTournament tree = new(3, (left, right) =>
        {
            int comparison = values[left].CompareTo(values[right]);
            return comparison != 0 ? comparison : left.CompareTo(right);
        });
        tree.SetActive(0, true);
        tree.SetActive(1, true);
        tree.SetActive(2, true);
        tree.Build();

        tree.Winner.Should().Be(1);
        values[1] = 40;
        tree.Replay(1);
        tree.Winner.Should().Be(2);
        tree.SetActive(2, false);
        tree.Replay(2);
        tree.Winner.Should().Be(0);
        tree.SetActive(0, false);
        tree.Replay(0);
        tree.Winner.Should().Be(1);
        tree.SetActive(1, false);
        tree.Replay(1);
        tree.Winner.Should().Be(-1);
    }

    [Fact]
    public void Build_handles_zero_and_one_leaf()
    {
        new MergeTournament(0, (_, _) => 0).Winner.Should().Be(-1);

        MergeTournament tree = new(1, (_, _) => 0);
        tree.SetActive(0, true);
        tree.Build();
        tree.Winner.Should().Be(0);
    }
}
