using System;
using System.IO;
using System.Threading.Tasks;
using DotNetGE.Assets;

namespace DotNetGE.Platform.Headless;

/// <summary>
/// A Content Area over a real directory (ADR 0016, ADR 0017): the baked manifest and Content Packs a build wrote, which a server, a tool or a test
/// runs a Game against. It serves files by name only, never by path, so the Game cannot read anything outside the directory. Each read runs on the
/// thread pool and is polled, so reading never blocks the Game thread.
/// </summary>
[UnstableApi]
public sealed class DirectoryContentArea : IContentArea
{
    private readonly string _directory;

    /// <summary>Serves the files of <paramref name="directory"/>.</summary>
    /// <exception cref="DirectoryNotFoundException">The directory does not exist.</exception>
    public DirectoryContentArea(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        _directory = Path.GetFullPath(directory);
        if (!Directory.Exists(_directory))
        {
            throw new DirectoryNotFoundException($"The content directory '{_directory}' does not exist.");
        }
    }

    /// <inheritdoc />
    public IContentRead Read(string name, long offset, int length)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!IsFileName(name))
        {
            return FileRead.Failed($"'{name}' is not a file name: a Content Area serves files by name and never by path.");
        }

        if (offset < 0 || length < -1)
        {
            return FileRead.Failed($"The range {offset}+{length} is not a range of the file '{name}'.");
        }

        return new FileRead(Path.Combine(_directory, name), name, offset, length);
    }

    private static bool IsFileName(string name)
    {
        if (name.Length == 0 || name == "." || name == "..")
        {
            return false;
        }

        foreach (var c in name)
        {
            if (c == '/' || c == '\\' || c == ':' || c == '\0')
            {
                return false;
            }
        }

        return name.IndexOfAny(Path.GetInvalidFileNameChars()) < 0;
    }

    private sealed class FileRead : IContentRead
    {
        private static readonly byte[] None = [];

        private readonly Task? _task;
        private byte[]? _data;
        private string _error = string.Empty;

        public FileRead(string path, string name, long offset, int length)
        {
            _task = Task.Run(() => Run(path, name, offset, length));
        }

        private FileRead(string error)
        {
            _error = error;
        }

        public byte[] Data => _data ?? None;

        public string Error => _error;

        public static FileRead Failed(string error) => new(error);

        public ContentReadStatus Poll()
        {
            if (_task is not null && !_task.IsCompleted)
            {
                return ContentReadStatus.Pending;
            }

            return _data is null ? ContentReadStatus.Failed : ContentReadStatus.Complete;
        }

        private void Run(string path, string name, long offset, int length)
        {
            try
            {
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.Read);
                var size = RandomAccess.GetLength(handle);
                var count = length < 0 ? size - offset : length;
                if (offset > size || count < 0 || offset + count > size)
                {
                    _error = $"The range {offset}+{length} is outside the file '{name}' of {size} bytes.";
                    return;
                }

                var data = new byte[count];
                var done = 0;
                while (done < count)
                {
                    var read = RandomAccess.Read(handle, data.AsSpan(done), offset + done);
                    if (read == 0)
                    {
                        _error = $"The file '{name}' ended early: it changed while it was being read.";
                        return;
                    }

                    done += read;
                }

                _data = data;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                _error = $"The file '{name}' cannot be read: {exception.Message}";
            }
        }
    }
}
