using System;
using System.IO;
using System.Security.Cryptography;

namespace TEdit.TexturePacks;

// Cache files are disposable. Never replace a complete file with a partial build.
internal static class TextureCacheFile
{
    public static BinaryReader Open(string path, uint magic)
    {
        var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete);
        try
        {
            Span<byte> expected = stackalloc byte[SHA256.HashSizeInBytes];
            stream.ReadExactly(expected);
            if (!expected.SequenceEqual(SHA256.HashData(stream))) throw new InvalidDataException("Invalid cache digest.");
            stream.Position = expected.Length;
            var reader = new BinaryReader(stream);
            if (reader.ReadUInt32() != magic) throw new InvalidDataException("Unknown cache format.");
            return reader;
        }
        catch
        {
            stream.Dispose();
            throw;
        }
    }

    public static void Write(string path, uint magic, Action<BinaryWriter> write)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var file = new FileStream(temp, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None))
            using (var writer = new BinaryWriter(file))
            {
                file.Position = SHA256.HashSizeInBytes;
                writer.Write(magic);
                write(writer);
                writer.Flush();
                file.Position = SHA256.HashSizeInBytes;
                byte[] hash = SHA256.HashData(file);
                file.Position = 0;
                file.Write(hash);
            }
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            File.Delete(temp);
        }
    }
}
