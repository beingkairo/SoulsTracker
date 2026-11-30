using System.IO;
using Soulstracker.Silksong;

namespace SoulsTracker.Infrastructure.Tests;

public sealed class SilksongSaveRunIdentityTests
{
    [Fact]
    public void IdentityFollowsSaveDataAndIsDistinctForReusedSlot()
    {
        var firstSave = new Dictionary<string, int>();
        Guid first = SaveRunIdentity.Attach(Read(firstSave), Write(firstSave));
        var restoredSave = new Dictionary<string, int>(firstSave);
        Assert.Equal(first, SaveRunIdentity.Attach(Read(restoredSave), Write(restoredSave)));

        var replacementSave = new Dictionary<string, int>();
        Guid replacement = SaveRunIdentity.Attach(Read(replacementSave), Write(replacementSave));
        Assert.NotEqual(first, replacement);
        Assert.NotEqual(Guid.Empty, first);
        Assert.NotEqual(Guid.Empty, replacement);
    }

    [Fact]
    public void PartialIdentityIsRejectedWithoutWritingReplacement()
    {
        var save = new Dictionary<string, int>();
        SaveRunIdentity.Attach(Read(save), Write(save));
        Assert.True(save.Remove(save.Keys.OrderBy(static key => key, StringComparer.Ordinal).First()));
        var original = new Dictionary<string, int>(save);

        Assert.Throws<InvalidDataException>(() => SaveRunIdentity.Attach(Read(save), Write(save)));
        Assert.Equal(original.OrderBy(static pair => pair.Key), save.OrderBy(static pair => pair.Key));
    }

    private static Func<string, int?> Read(Dictionary<string, int> save) => key => save.TryGetValue(key, out int value) ? value : null;
    private static Action<string, int> Write(Dictionary<string, int> save) => (key, value) => save.Add(key, value);
}
