using System.Reflection.PortableExecutable;
using Avalonia.Platform;
using TEdit5.Views;

namespace TEdit5.Tests;

public class ApplicationIconTests
{
    [Test, TestExecutor<HeadlessExecutor>]
    public async Task ApplicationHostAndDialogUseTheSharedTEditIcon()
    {
        // The SDK copies the assembly's Win32 resources to the published Windows apphost.
        using var assembly = File.OpenRead(typeof(App).Assembly.Location);
        using var pe = new PEReader(assembly);
        var directory = pe.PEHeaders.PEHeader!.ResourceTableDirectory;
        var resources = pe.GetSectionData(directory.RelativeVirtualAddress).GetContent(0, directory.Size);
        using var stream = AssetLoader.Open(new Uri("avares://TEdit5/Assets/te.ico"));
        using var icon = new BinaryReader(stream);
        icon.ReadUInt16(); // reserved
        await Assert.That(icon.ReadUInt16()).IsEqualTo((ushort)1);
        var count = icon.ReadUInt16();
        await Assert.That(count > 0).IsTrue();
        for (int i = 0; i < count; i++)
        {
            // Each 16-byte ICO entry ends with its frame's length and file offset.
            stream.Position = 6 + i * 16 + 8;
            int length = icon.ReadInt32();
            stream.Position = icon.ReadInt32();
            var frame = icon.ReadBytes(length);
            await Assert.That(resources.AsSpan().IndexOf(frame) >= 0).IsTrue();
        }

        var about = new AboutWindow();
        try
        {
            about.Show();
            await Assert.That(about.Icon).IsNotNull();
        }
        finally { about.Close(); }
    }
}
