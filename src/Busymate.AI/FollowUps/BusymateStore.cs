// Busymate AI — where the follow-ups state lives on this PC.
//
// The visitor token is protected with DPAPI (current user scope, bound to the assistant slug as
// entropy) and written to a per-user file. It is never logged. A value that does not open is
// deleted (fail closed). The opener caps are not secret and live in a plain file next to it.

using System;
using System.IO;
using System.Security.Cryptography;
using System.Text;

namespace Busymate.AI;

/// <summary>Storage for the visitor token and the opener caps. Implement it to keep them somewhere else.</summary>
public interface IBusymateStore
{
    /// <summary>The visitor token for <paramref name="assistant"/>, or null.</summary>
    string? LoadToken(string assistant);

    /// <summary>Stores (replaces) the visitor token.</summary>
    void SaveToken(string assistant, string token);

    /// <summary>Deletes the visitor token (sign-out).</summary>
    void DeleteToken(string assistant);

    /// <summary>The opener caps state, or null.</summary>
    string? LoadCaps(string assistant);

    /// <summary>Stores the opener caps state.</summary>
    void SaveCaps(string assistant, string value);
}

/// <summary>
/// The default store: %LOCALAPPDATA%\Busymate.AI\followups\&lt;assistant&gt;.token (DPAPI, current user)
/// and &lt;assistant&gt;.caps.
/// </summary>
public sealed class BusymateFileStore : IBusymateStore
{
    private readonly string directory;

    /// <summary>Creates the store under <paramref name="directory"/> (default %LOCALAPPDATA%\Busymate.AI\followups).</summary>
    public BusymateFileStore(string? directory = null)
    {
        this.directory = directory ?? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Busymate.AI", "followups");
    }

    /// <inheritdoc />
    public string? LoadToken(string assistant)
    {
        var path = PathFor(assistant, "token");
        if (path is null || !File.Exists(path)) return null;
        try
        {
            var bytes = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy(assistant), DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(bytes);
        }
        catch (Exception)
        {
            // Not ours, from another user, or damaged: fail closed.
            TryDelete(path);
            return null;
        }
    }

    /// <inheritdoc />
    public void SaveToken(string assistant, string token)
    {
        var path = PathFor(assistant, "token");
        if (path is null) return;
        try
        {
            Directory.CreateDirectory(directory);
            var sealedBytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), Entropy(assistant), DataProtectionScope.CurrentUser);
            WriteAtomic(path, sealedBytes);
        }
        catch (Exception)
        {
            // Without a stored token the badge still works while the chat is open.
        }
    }

    /// <inheritdoc />
    public void DeleteToken(string assistant)
    {
        var path = PathFor(assistant, "token");
        if (path is not null) TryDelete(path);
    }

    /// <inheritdoc />
    public string? LoadCaps(string assistant)
    {
        var path = PathFor(assistant, "caps");
        try { return path is not null && File.Exists(path) ? File.ReadAllText(path, Encoding.UTF8) : null; }
        catch (Exception) { return null; }
    }

    /// <inheritdoc />
    public void SaveCaps(string assistant, string value)
    {
        var path = PathFor(assistant, "caps");
        if (path is null) return;
        try
        {
            Directory.CreateDirectory(directory);
            WriteAtomic(path, Encoding.UTF8.GetBytes(value));
        }
        catch (Exception)
        {
            // Caps are best effort.
        }
    }

    private string? PathFor(string assistant, string extension) =>
        BusymateOrigins.IsAssistantSlug(assistant) ? Path.Combine(directory, assistant + "." + extension) : null;

    private static byte[] Entropy(string assistant) => Encoding.UTF8.GetBytes("ai.busymate.sdk.visitor:" + assistant);

    private static void WriteAtomic(string path, byte[] bytes)
    {
        var temp = path + ".tmp";
        File.WriteAllBytes(temp, bytes);
        File.Move(temp, path, true);
    }

    private static void TryDelete(string path)
    {
        try { File.Delete(path); } catch (Exception) { /* gone */ }
    }
}

/// <summary>A store that keeps everything in memory (tests, or hosts that must not touch disk).</summary>
public sealed class BusymateMemoryStore : IBusymateStore
{
    private readonly System.Collections.Generic.Dictionary<string, string> values = new(StringComparer.Ordinal);

    /// <inheritdoc />
    public string? LoadToken(string assistant) => values.TryGetValue("t:" + assistant, out var v) ? v : null;

    /// <inheritdoc />
    public void SaveToken(string assistant, string token) => values["t:" + assistant] = token;

    /// <inheritdoc />
    public void DeleteToken(string assistant) => values.Remove("t:" + assistant);

    /// <inheritdoc />
    public string? LoadCaps(string assistant) => values.TryGetValue("c:" + assistant, out var v) ? v : null;

    /// <inheritdoc />
    public void SaveCaps(string assistant, string value) => values["c:" + assistant] = value;
}
