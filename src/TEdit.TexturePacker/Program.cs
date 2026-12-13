using System.IO.Compression;
using System.Text;
using Microsoft.Xna.Framework;
using TEdit.TexturePacks;
using TEdit.TexturePacker;

if (args.Length != 2)
{
    Console.Error.WriteLine("Usage: TEdit.TexturePacker <Terraria Content> <output directory>");
    return 1;
}

string root = Path.GetFullPath(args[0]);
string output = Path.GetFullPath(args[1]);
var available = Directory.EnumerateFiles(Path.Combine(root, "Images"), "*.xnb", SearchOption.AllDirectories)
    .ToDictionary(p => Path.GetRelativePath(root, p)[..^4].Replace('\\', '/'), StringComparer.OrdinalIgnoreCase);
var eligible = VanillaTextures.Names(name => File.OpenRead(Path.Combine(AppContext.BaseDirectory, "Data", name + ".json"))).Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
var names = eligible.Select(n => "Images/" + n).Where(available.ContainsKey).Order(StringComparer.Ordinal).ToArray();
// Missing variants are normal, but a missing base sheet must not silently shrink a new pack.
var missing = eligible.Where(n => n == "Item_1" || n.StartsWith("Wall_", StringComparison.Ordinal) ||
    (n.StartsWith("Tiles_", StringComparison.Ordinal) && int.TryParse(n.AsSpan(6), out _)))
    .Where(n => !available.ContainsKey("Images/" + n)).ToArray();
if (missing.Length != 0)
    throw new InvalidDataException($"Incomplete vanilla installation. Missing base sheets: {string.Join(", ", missing)}");
Directory.CreateDirectory(output);
var options = new ParallelOptions { MaxDegreeOfParallelism = Math.Min(8, Environment.ProcessorCount) };
long sourceBytes = names.Sum(n => new FileInfo(available[n]).Length);
Console.WriteLine($"{names.Length:N0} vanilla sheets, {sourceBytes:N0} XNB bytes");
foreach (var (scale, file) in new[] { (2, TexturePack.FileName), (1, "Vanilla.full.tpack"), (4, "Vanilla.quarter.tpack") })
{
    var sheets = new Sheet[names.Length];
    Parallel.For(0, names.Length, options, i =>
    {
        var (width, height, pixels) = ReadTexture(names[i]);
        byte[] data = SheetEncoder.Encode(pixels, width, height, scale, out bool exact);
        sheets[i] = new Sheet(names[i], width, height, data, exact);
    });

    byte[] bytes = WritePack(sheets);
    var pack = new TexturePack(bytes);
    Parallel.ForEach(sheets, options, sheet =>
    {
        var (w, h, original) = ReadTexture(sheet.Name);
        if (!pack.TryRead(sheet.Name, out int width, out int height, out var pixels) || width != w || height != h)
            throw new InvalidDataException($"Wrong dimensions for {sheet.Name}");
        for (int i = 0; i < pixels.Length; i++)
        {
            if (pixels[i].A != original[i].A) throw new InvalidDataException($"Alpha mismatch for {sheet.Name} pixel {i}");
            if (sheet.Exact && original[i].A == 255 && pixels[i] != original[i])
                throw new InvalidDataException($"Color mismatch for {sheet.Name} pixel {i}");
        }
    });
    File.WriteAllBytes(Path.Combine(output, file), bytes);
    Console.WriteLine($"{file}: {bytes.Length:N0} bytes ({(double)bytes.Length/sourceBytes:P2} of XNB), " +
        $"{sheets.Count(s => s.Exact):N0} sheets with uniform {scale}x{scale} blocks. All dimensions and alpha verified.");
}
return 0;

static byte[] WritePack(Sheet[] sheets)
{
    using var stream = new MemoryStream();
    using var header = new BinaryWriter(stream);
    header.Write(TexturePack.Magic);
    header.Write(0);
    foreach (var sheet in sheets) header.Write(sheet.Data);
    int index = checked((int)stream.Position);
    using (var compressed = new BrotliStream(stream, CompressionLevel.SmallestSize, leaveOpen: true))
    using (var writer = new BinaryWriter(compressed))
    {
        foreach (var sheet in sheets)
        {
            var name = Encoding.UTF8.GetBytes(sheet.Name);
            writer.Write(checked((byte)name.Length));
            writer.Write(name);
            writer.Write(checked((ushort)sheet.Width));
            writer.Write(checked((ushort)sheet.Height));
            writer.Write7BitEncodedInt(sheet.Data.Length);
        }
    }
    stream.Position = 4;
    header.Write(index);
    return stream.ToArray();
}

(int Width, int Height, Color[] Pixels) ReadTexture(string name)
{
    using var input = File.OpenRead(available[name]);
    using var sheet = XnbTextureReader.Read(name, input);
    return (sheet.Width, sheet.Height, sheet.Colors.ToArray());
}

internal record Sheet(string Name, int Width, int Height, byte[] Data, bool Exact);
