using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading.Tasks;
using TEdit.Editor.Plugins;
using TEdit.Editor.Undo;
using TEdit.Geometry;
using TEdit.Terraria;

namespace TEdit.Editor.Undo
{
    public partial class UndoManager
    {
        // Undo/redo can reuse a buffer's path immediately. Schedule the snapshot behind
        // the writer, before the next history operation or document disposal can reuse it.
        internal void CaptureReplayFrame(int previous, ReplayFrame frame, Action<Exception> failed)
        {
            var path = _currentEditIndex > previous
                ? string.Format(UndoFile, previous)
                : string.Format(RedoFile, previous);
            _pendingClose = CaptureAsync(_pendingClose);

            async Task CaptureAsync(Task writer)
            {
                await writer.ConfigureAwait(false);
                try { frame.Data = await File.ReadAllBytesAsync(path).ConfigureAwait(false); }
                catch (Exception ex) { failed(ex); }
            }
        }

        internal Task PendingReplayFrames => _pendingClose;
    }
}

namespace TEdit5.Services.Plugins
{
    internal sealed class ReplayCapture : IDisposable
    {
        private readonly UndoManager _undo;
        private readonly Stopwatch _clock = Stopwatch.StartNew();
        private readonly ReplayFile _file;
        private int _index;
        private Exception? _failed;

        public ReplayCapture(UndoManager undo, World world)
        {
            _undo = undo;
            _index = undo.CurrentEditIndex;
            _file = new ReplayFile { StartTime = DateTime.UtcNow, BaselineWorld = world };
            _undo.PropertyChanged += OnEdit;
        }

        public int Count => _file.Frames.Count;
        public TimeSpan Elapsed => _clock.Elapsed;
        public string Name => string.Join("-", _file.BaselineWorld.Title.Split(Path.GetInvalidFileNameChars())) +
            $"_{_file.StartTime:yyyyMMddHHmm}.TEditReplay";

        private void OnEdit(object? sender, PropertyChangedEventArgs args)
        {
            if (args.PropertyName != nameof(UndoManager.CurrentEditIndex) || _index == _undo.CurrentEditIndex) return;
            var frame = new ReplayFrame { Index = Count, Time = _clock.ElapsedMilliseconds };
            _file.Frames.Add(frame);
            _undo.CaptureReplayFrame(_index, frame, ex => _failed = ex);
            _index = _undo.CurrentEditIndex;
        }

        public Task<ReplayFile> FinishAsync()
        {
            Dispose();
            return SnapshotAsync();
        }

        // The caller holds the world operation until Save succeeds. Keep listening
        // on failure so the user can continue editing and retry the recording.
        internal async Task<ReplayFile> SnapshotAsync()
        {
            _file.TotalTime = _clock.ElapsedMilliseconds;
            await _undo.PendingReplayFrames;
            if (_failed != null) throw new IOException(_failed.Message, _failed);
            return _file;
        }

        public void Dispose()
        {
            _clock.Stop();
            _undo.PropertyChanged -= OnEdit;
        }

        public static void Save(ReplayFile recording, string path)
        {
            var world = recording.BaselineWorld;
            var lastSave = world.LastSave;
            var revision = world.FileRevision;
            string temp = Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, Path.GetRandomFileName());
            try
            {
                recording.Save(temp);
                File.Move(temp, path, true);
            }
            finally
            {
                world.LastSave = lastSave;
                world.FileRevision = revision;
                File.Delete(temp);
            }
        }

        public static (World World, ReplayPlayer Player, RectangleInt32[] Regions) Open(string path)
        {
            // Validate offsets before the shared TERP reader allocates frame buffers.
            using (var stream = File.OpenRead(path))
            using (var reader = new BinaryReader(stream))
            {
                if (!reader.ReadBytes(4).AsSpan().SequenceEqual("TERP"u8) ||
                    reader.ReadInt32() != ReplayFile.FormatVersion) throw new InvalidDataException();
                reader.ReadInt64();
                long duration = reader.ReadInt64();
                int count = reader.ReadInt32();
                if (duration < 0 || duration >= TimeSpan.MaxValue.TotalMilliseconds ||
                    count < 0 || count > stream.Length / 12) throw new InvalidDataException();
                SkipData();
                long previous = 0;
                for (int i = 0; i < count; i++)
                {
                    var time = reader.ReadInt64();
                    if (time < previous || time > duration) throw new InvalidDataException();
                    previous = time;
                    SkipData();
                }
                if (!reader.ReadBytes(4).AsSpan().SequenceEqual("TERP"u8) || stream.Position != stream.Length)
                    throw new InvalidDataException();

                void SkipData()
                {
                    int length = reader.ReadInt32();
                    if (length < 4 || length > stream.Length - stream.Position) throw new InvalidDataException();
                    stream.Position += length;
                }
            }
            var file = new ReplayFile();
            file.Load(path);
            var world = file.BaselineWorld;
            // Compute each frame's dirty area once, off the UI thread. Panning and
            // playback should not reset the UVs for the entire world on each edit.
            var regions = new RectangleInt32[file.Frames.Count];
            foreach (var frame in file.Frames)
            {
                int left = world.TilesWide, top = world.TilesHigh, right = 0, bottom = 0;
                using var reader = new BinaryReader(new MemoryStream(frame.Data));
                foreach (var tile in UndoBuffer.ReadUndoTilesFromStream(reader, world.TileFrameImportant))
                {
                    var point = tile.Location;
                    if (!world.ValidTileLocation(point)) throw new InvalidDataException();
                    left = Math.Min(left, point.X);
                    top = Math.Min(top, point.Y);
                    right = Math.Max(right, point.X + 1);
                    bottom = Math.Max(bottom, point.Y + 1);
                }
                if (right > left) regions[frame.Index] = new(left, top, right - left, bottom - top);
            }
            return (world, new ReplayPlayer(file), regions);
        }
    }
}
