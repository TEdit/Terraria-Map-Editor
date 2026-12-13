using Shouldly;
using TEdit.Common;

namespace TEdit.Terraria.Tests;

public class FilePathUtilityTests
{
    [Test]
    [Arguments("MyWorld.wld", "MyWorld.wld")]
    [Arguments("MyWorld.wld.bak", "MyWorld.wld")]
    [Arguments("MyWorld.wld.TEdit", "MyWorld.wld")]
    [Arguments("MyWorld.wld.bak.TEdit", "MyWorld.wld")]
    [Arguments("MyWorld.wld.bak.TEdit.TEdit.TEdit", "MyWorld.wld")]
    [Arguments("MyWorld.wld.autosave", "MyWorld.wld")]
    [Arguments("MyWorld.wld.autosave.tmp", "MyWorld.wld")]
    [Arguments("MyWorld.wld.tmp", "MyWorld.wld")]
    [Arguments("SomeFile.txt", "SomeFile.txt")]
    [Arguments("NoExtension", "NoExtension")]
    public void NormalizeWorldFilePath_StripBackupExtensions(string input, string expected)
    {
        FilePathUtility.NormalizeWorldFilePath(input).ShouldBe(expected);
    }

    [Test]
    public void NormalizeWorldFilePath_Null_ReturnsNull()
    {
        FilePathUtility.NormalizeWorldFilePath(null).ShouldBeNull();
    }

    [Test]
    public void NormalizeWorldFilePath_Empty_ReturnsEmpty()
    {
        FilePathUtility.NormalizeWorldFilePath("").ShouldBe("");
    }

    [Test]
    [Arguments("MyWorld.wld.bak", true)]
    [Arguments("MyWorld.wld.TEdit", true)]
    [Arguments("MyWorld.wld.autosave", true)]
    [Arguments("MyWorld.wld.tmp", true)]
    [Arguments("MyWorld.wld", false)]
    [Arguments("MyWorld.txt", false)]
    [Arguments(null, false)]
    [Arguments("", false)]
    public void IsBackupFile_DetectsCorrectly(string? input, bool expected)
    {
        FilePathUtility.IsBackupFile(input).ShouldBe(expected);
    }

    [Test]
    [Arguments(0L, "0 B")]
    [Arguments(1023L, "1023 B")]
    [Arguments(1024L, "1 KB")]
    [Arguments(1536L, "1.5 KB")]
    [Arguments(1048576L, "1 MB")]
    [Arguments(1073741824L, "1 GB")]
    public void FormatFileSize_FormatsCorrectly(long bytes, string expected)
    {
        FilePathUtility.FormatFileSize(bytes).ShouldBe(expected);
    }
}
