using TEdit.Common.IO;
using TEdit.ViewModel;
using Shouldly;

namespace TEdit.Tests.ViewModel;

public class NbtNodeViewModelTests
{
    [Test]
    public void LargeShortListUsesBoundedPagesAndSearchesUnexpandedValues()
    {
        var values = Enumerable.Repeat((short)72, 20000).ToList();
        values[19999] = -250;
        var root = NbtNodeViewModel.FromTag("packed", values);

        root.ChildCount.ShouldBe(20000);
        root.Children.ShouldHaveSingleItem(); // Expansion placeholder.
        root.MatchesSearch("-250").ShouldBeTrue();
        root.MatchesSearch("[19999]").ShouldBeTrue();
        root.MatchesSearch("missing").ShouldBeFalse();
        root.Children.ShouldHaveSingleItem();

        root.IsExpanded = true;
        root.Children.Count.ShouldBeInRange(2, 128);
        var group = root.Children[^1];
        group.IsExpanded = true;
        group.Children.Count.ShouldBeInRange(2, 128);
        var page = group.Children[^1];
        page.IsExpanded = true;
        page.Children[^1].Name.ShouldBe("[19999]");
        page.Children[^1].ValuePreview.ShouldBe("-250");
    }

    [Test]
    public void EntityNavigationExpandsOnlyTheMatchingPage()
    {
        var entities = Enumerable.Range(0, 300).Select(x => new TagCompound
        {
            ["x"] = x,
            ["y"] = 10,
            ["items"] = new List<TagCompound>()
        }).ToList();
        var root = NbtNodeViewModel.FromTag("chests", entities);

        var node = root.FindEntity(NbtEntityKind.Chest, 256, 10).ShouldBeOfType<NbtNodeViewModel>();
        node.Name.ShouldBe("[256]");
        node.RawValue.ShouldBeSameAs(entities[256]);
        root.IsExpanded.ShouldBeTrue();
        root.Children[0].IsExpanded.ShouldBeFalse();
        root.Children[^1].IsExpanded.ShouldBeTrue();

        entities.Add(new TagCompound { ["x"] = 300, ["y"] = 10, ["items"] = new List<TagCompound>() });
        root.FindEntity(NbtEntityKind.Chest, 300, 10).ShouldBeNull();
    }
}
