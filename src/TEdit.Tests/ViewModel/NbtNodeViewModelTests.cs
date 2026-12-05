using TEdit.Common.IO;
using TEdit.ViewModel;
using Xunit;

namespace TEdit.Tests.ViewModel;

public class NbtNodeViewModelTests
{
    [Fact]
    public void LargeShortListUsesBoundedPagesAndSearchesUnexpandedValues()
    {
        var values = Enumerable.Repeat((short)72, 20000).ToList();
        values[19999] = -250;
        var root = NbtNodeViewModel.FromTag("packed", values);

        Assert.Equal(20000, root.ChildCount);
        Assert.Single(root.Children); // Expansion placeholder.
        Assert.True(root.MatchesSearch("-250"));
        Assert.True(root.MatchesSearch("[19999]"));
        Assert.False(root.MatchesSearch("missing"));
        Assert.Single(root.Children);

        root.IsExpanded = true;
        Assert.InRange(root.Children.Count, 2, 128);
        var group = root.Children[^1];
        group.IsExpanded = true;
        Assert.InRange(group.Children.Count, 2, 128);
        var page = group.Children[^1];
        page.IsExpanded = true;
        Assert.Equal("[19999]", page.Children[^1].Name);
        Assert.Equal("-250", page.Children[^1].ValuePreview);
    }

    [Fact]
    public void EntityNavigationExpandsOnlyTheMatchingPage()
    {
        var entities = Enumerable.Range(0, 300).Select(x => new TagCompound
        {
            ["x"] = x,
            ["y"] = 10,
            ["items"] = new List<TagCompound>()
        }).ToList();
        var root = NbtNodeViewModel.FromTag("chests", entities);

        var node = Assert.IsType<NbtNodeViewModel>(root.FindEntity(NbtEntityKind.Chest, 256, 10));
        Assert.Equal("[256]", node.Name);
        Assert.Same(entities[256], node.RawValue);
        Assert.True(root.IsExpanded);
        Assert.False(root.Children[0].IsExpanded);
        Assert.True(root.Children[^1].IsExpanded);

        entities.Add(new TagCompound { ["x"] = 300, ["y"] = 10, ["items"] = new List<TagCompound>() });
        Assert.Null(root.FindEntity(NbtEntityKind.Chest, 300, 10));
    }
}
