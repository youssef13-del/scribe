using System.Buffers.Binary;
using System.Security.Cryptography;

namespace Scribe;

// One key per archive, monotonically numbered GCM records. The first record
// contains the exact lengths. No file paths from an archive are extracted.
internal static class LibraryArchive
{
    const int Block = 1024 * 1024, MaxJson = 128 * Block, TagSize = 16;
    const long MaxAudio = 32L * 86400000 + 44;
    static ReadOnlySpan<byte> Signature => "SCRIBE01"u8;

    static AesGcm Cipher(string password, byte[] header)
    {
        var key = Rfc2898DeriveBytes.Pbkdf2(password, header.AsSpan(8), 600000, HashAlgorithmName.SHA256, 32);
        try
        {
            return new AesGcm(key, TagSize);
        }
        finally { CryptographicOperations.ZeroMemory(key); }
    }

    sealed class Records(Stream container, AesGcm cipher, byte[] header)
    {
        readonly byte[] nonce = new byte[12], tag = new byte[TagSize], encrypted = new byte[Block];
        ulong number;
        public void Transfer(Span<byte> data, bool writing)
        {
            BinaryPrimitives.WriteUInt64BigEndian(nonce.AsSpan(4), number++);
            var buffer = encrypted.AsSpan(0, data.Length);
            if (writing)
            {
                cipher.Encrypt(nonce, data, buffer, tag, header);
                container.Write(buffer);
                container.Write(tag);
            }
            else
            {
                container.ReadExactly(buffer);
                container.ReadExactly(tag);
                cipher.Decrypt(nonce, buffer, tag, data, header);
            }
        }

        public void Copy(Stream plain, long bytes, bool writing, CancellationToken token)
        {
            byte[] buffer = new byte[Block];
            try
            {
                while (bytes > 0)
                {
                    token.ThrowIfCancellationRequested();
                    int size = (int)Math.Min(Block, bytes);
                    var part = buffer.AsSpan(0, size);
                    if (writing)
                        plain.ReadExactly(part);
                    Transfer(part, writing);
                    if (!writing)
                        plain.Write(part);
                    bytes -= size;
                }
            }
            finally { CryptographicOperations.ZeroMemory(buffer); }
        }
    }

    public static void Write(Session session, string path, string password, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Enter a password.");
        var tmp = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            Library.CheckSessionFiles(session.Folder);
            var destination = Path.GetFullPath(path);
            if (Library.OwnedFiles.Any(name => string.Equals(destination,
                Path.GetFullPath(Path.Combine(session.Folder, name)), StringComparison.OrdinalIgnoreCase)))
                throw new IOException("Choose a destination that does not replace session data.");
            using var audio = File.Exists(session.AudioPath) ? File.OpenRead(session.AudioPath) : null;
            using var json = new MemoryStream();
            JsonSerializer.Serialize(json, session);
            json.Position = 0;
            long size = audio?.Length ?? 0;
            if (json.Length > MaxJson || size > MaxAudio)
                throw new IOException("This session is too large for a protected copy.");
            using (var file = new FileStream(tmp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                byte[] header = RandomNumberGenerator.GetBytes(24);
                Signature.CopyTo(header);
                file.Write(header);
                using var cipher = Cipher(password, header);
                var frames = new Records(file, cipher, header);
                Span<byte> lengths = stackalloc byte[16];
                BinaryPrimitives.WriteInt64LittleEndian(lengths, json.Length);
                BinaryPrimitives.WriteInt64LittleEndian(lengths[8..], size);
                frames.Transfer(lengths, true);
                frames.Copy(json, json.Length, true, token);
                if (audio != null)
                    frames.Copy(audio, size, true, token);
                file.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            File.Move(tmp, path, true);
        }
        finally { if (File.Exists(tmp)) File.Delete(tmp); }
    }

    public static Session Read(string root, string path, string password, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        using var file = File.OpenRead(path);
        byte[] header = new byte[24];
        file.ReadExactly(header);
        if (!header.AsSpan(0, 8).SequenceEqual(Signature))
            throw new InvalidDataException("Not a supported Scribe archive.");
        using var cipher = Cipher(password, header);
        var frames = new Records(file, cipher, header);
        Span<byte> lengths = stackalloc byte[16];
        frames.Transfer(lengths, false);
        long jsonSize = BinaryPrimitives.ReadInt64LittleEndian(lengths);
        long audioSize = BinaryPrimitives.ReadInt64LittleEndian(lengths[8..]);
        if (jsonSize is <= 0 or > MaxJson || audioSize is < 0 or > MaxAudio ||
           file.Length - file.Position != jsonSize + audioSize + TagSize * ((jsonSize + Block - 1) / Block + (audioSize + Block - 1) / Block))
            throw new InvalidDataException("Incomplete or damaged archive.");
        using var json = new MemoryStream((int)jsonSize);
        frames.Copy(json, jsonSize, false, token);
        json.Position = 0;
        var session = Library.Validate(JsonSerializer.Deserialize<Session>(json));
        var id = Guid.NewGuid().ToString("N");
        var stage = Path.Combine(root, "restore-" + id);
        var destination = Path.Combine(root, id);
        Directory.CreateDirectory(stage);
        try
        {
            session.Folder = stage;
            if (audioSize > 0)
            {
                using var audio = new FileStream(session.AudioPath, FileMode.CreateNew, FileAccess.Write, FileShare.None);
                frames.Copy(audio, audioSize, false, token);
                audio.Flush(true);
            }
            token.ThrowIfCancellationRequested();
            Library.Save(session);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, destination);
            session.Folder = destination;
            return session;
        }
        catch
        {
            // Keep the original failure even if a scanner temporarily locks a file.
            foreach (var name in new[] { "session.json", "transcript.txt", "audio.wav" })
            {
                try
                {
                    File.Delete(Path.Combine(stage, name));
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            }
            try
            {
                Directory.Delete(stage);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
            throw;
        }
    }
}
