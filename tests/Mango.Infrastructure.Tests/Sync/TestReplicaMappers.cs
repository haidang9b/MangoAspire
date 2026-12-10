using Mango.Infrastructure.Sync;

namespace Mango.Infrastructure.Tests.Sync;

/// <summary>Copies <see cref="TestItemData"/> onto its replica and records each call.</summary>
public sealed class TestItemReplicaMapper : ISyncMapper<TestItemData, TestItemReplica>
{
    /// <summary>Each call, with the replica's <c>IsDeleted</c> as the mapper saw it.</summary>
    public List<(TestItemData Data, Guid ReplicaId, bool IsNew, bool IsDeleted)> Calls { get; } = [];

    /// <summary>Throws after copying the fields, as a failing side effect (indexing, say) would.</summary>
    public bool ThrowAfterApplying { get; set; }

    public Task ApplyAsync(TestItemData data, TestItemReplica replica, bool isNew, CancellationToken cancellationToken)
    {
        Calls.Add((data, replica.Id, isNew, replica.IsDeleted));
        replica.Name = data.Name;

        if (ThrowAfterApplying)
        {
            throw new InvalidOperationException("The mapper failed.");
        }

        return Task.CompletedTask;
    }
}

/// <summary>Copies <see cref="TestNoteData"/> onto its replica.</summary>
public sealed class TestNoteReplicaMapper : ISyncMapper<TestNoteData, TestNoteReplica>
{
    public Task ApplyAsync(TestNoteData data, TestNoteReplica replica, bool isNew, CancellationToken cancellationToken)
    {
        replica.Text = data.Text;
        return Task.CompletedTask;
    }
}
