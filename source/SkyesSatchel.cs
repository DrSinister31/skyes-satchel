// Copyright (c) 2026 Aporia Nous. See LICENSE.
// Skye's Satchel for Elden Ring 1.04 - the window. skyes_satchel.c is the part that runs in the game.
//
// What this program touches:
//   reads   Steam's install path in the registry, libraryfolders.vdf, eldenring.exe's version, mod loader configs
//   writes  skyes_satchel.dll and one entry in the config you selected (Install/Uninstall)
//           SkyesSatchel\request.txt next to that DLL (Give)
//           a copy of %APPDATA%\EldenRing (Back up saves)
//           %APPDATA%\SkyesSatchel\setup.txt (the setup you picked)
// No network access, no admin rights, does not start other programs.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Win32;

[assembly: AssemblyTitle("Skye's Satchel")]
[assembly: AssemblyProduct("Skye's Satchel")]
[assembly: AssemblyDescription("Offline item giver front end for Elden Ring 1.04 with common mod loaders")]
[assembly: AssemblyCopyright("Copyright (c) 2026 Aporia Nous")]
[assembly: AssemblyCompany("Aporia Nous")]
[assembly: AssemblyVersion("2.2.0.0")]
[assembly: AssemblyFileVersion("2.2.0.0")]

namespace SkyesSatchel
{
public class Item
{
    public string Name;
    public uint Id;
    public int MaxLevel;
    public bool IsAmmo { get { return Id >= 50000000 && Id < 0x10000000; } }
    public bool Stackable { get { return IsAmmo || (Id >> 28) == 4; } }
    public string Category
    {
        get
        {
            switch (Id >> 28)
            {
                case 0: return "Weapons";
                case 1: return "Armor";
                case 2: return "Talismans";
                case 8: return "Ashes of War";
                default: return "Goods";
            }
        }
    }
    public uint IdAt(int level) { return Id + (uint)Math.Max(0, Math.Min(level, MaxLevel)); }
}

public enum Loader { ModEngine3, ModEngine2, EldenModLoader }

// One place Skye's Satchel can be installed: a .me3 profile, a Mod Engine 2 .toml, or Elden Mod Loader's mods folder.
public class Setup
{
    public Loader Kind;
    public string Config;   // .me3, .toml, or mod_loader_config.ini (never edited)
    public string Dir { get { return Path.GetDirectoryName(Config); } }

    // Where Install puts the DLL when the config does not already name one.
    public string DefaultDll
    {
        get
        {
            string sub = Kind == Loader.ModEngine3 ? "natives" : Kind == Loader.EldenModLoader ? "mods" : "";
            return Path.Combine(Dir, sub, Core.Dll);
        }
    }

    // A standard Mod Engine 2 config takes a relative path. Others (such as the randomizer's) may be
    // resolved from a different folder, so they get the full path.
    public string Entry
    {
        get
        {
            if (Kind == Loader.ModEngine3) return "natives/" + Core.Dll;
            return Path.GetFileName(Config).Equals("config_eldenring.toml", StringComparison.OrdinalIgnoreCase) ? Core.Dll : DefaultDll;
        }
    }

    public override string ToString()
    {
        return (Kind == Loader.ModEngine3 ? "Mod Engine 3" : Kind == Loader.ModEngine2 ? "Mod Engine 2" : "Elden Mod Loader") + ":  " + Config;
    }

    // Returns null when the file is not something we can install into.
    public static Setup From(string file)
    {
        if (string.IsNullOrEmpty(file) || !File.Exists(file)) return null;
        file = Path.GetFullPath(file);
        string name = Path.GetFileName(file).ToLowerInvariant(), ext = Path.GetExtension(name);
        if (ext == ".me3") return new Toml(Core.ReadConfig(file)).IsEldenRingProfile() ? new Setup { Kind = Loader.ModEngine3, Config = file } : null;
        if (ext == ".toml") return new Toml(Core.ReadConfig(file)).HasList("external_dlls") ? new Setup { Kind = Loader.ModEngine2, Config = file } : null;
        if (name == "mod_loader_config.ini" && File.Exists(Path.Combine(Path.GetDirectoryName(file), "dinput8.dll")))
            return new Setup { Kind = Loader.EldenModLoader, Config = file };
        return null;
    }
}

// Just enough TOML to add or remove one DLL without disturbing anything else in the file.
// "mask" is the text with comments blanked and strings replaced by 's', so brackets, commas and
// keys found in it are always real structure. Positions match the original text.
public class Toml
{
    readonly string text, mask;

    public class DllEntry { public int Start, End; public string Path; public bool Enabled; }

    public Toml(string t)
    {
        text = t;
        char[] m = t.ToCharArray();
        for (int i = 0; i < t.Length; )
        {
            char c = t[i];
            if (c == '#') { while (i < t.Length && t[i] != '\n') m[i++] = ' '; continue; }
            if (c != '"' && c != '\'') { i++; continue; }
            int start = i;
            bool multi = i + 2 < t.Length && t[i + 1] == c && t[i + 2] == c;
            i += multi ? 3 : 1;
            while (i < t.Length)
            {
                if (c == '"' && t[i] == '\\') { i += 2; continue; }
                if (multi ? string.CompareOrdinal(t, i, new string(c, 3), 0, 3) == 0 : t[i] == c) { i += multi ? 3 : 1; break; }
                if (!multi && t[i] == '\n') throw new InvalidDataException("The config has an unfinished string, so it was not changed.");
                i++;
            }
            if (i > t.Length) i = t.Length;
            for (int k = start; k < i; k++) m[k] = 's';
        }
        mask = new string(m);
    }

    static string Unquote(string s)
    {
        s = s.Trim();
        if (s.Length < 2) return "";
        string inner = s.Substring(1, s.Length - 2);
        return s[0] == '\'' ? inner : inner.Replace("\\\\", "\\").Replace("\\\"", "\"");
    }

    // The string or word assigned to a key directly inside [from, to), ignoring nested tables.
    string Value(string key, int from, int to)
    {
        int depth = 0;
        for (int i = from; i < to; i++)
        {
            char c = mask[i];
            if (c == '{' || c == '[') depth++;
            else if (c == '}' || c == ']') depth--;
            else if (depth == 0 && string.CompareOrdinal(mask, i, key, 0, key.Length) == 0 && (i == from || " \t\r\n,{".IndexOf(mask[i - 1]) >= 0))
            {
                int p = i + key.Length;
                while (p < to && (mask[p] == ' ' || mask[p] == '\t')) p++;
                if (p >= to || mask[p] != '=') continue;
                p++;
                while (p < to && (mask[p] == ' ' || mask[p] == '\t')) p++;
                int e = p;
                while (e < to && (mask[e] == 's' || char.IsLetterOrDigit(mask[e]))) e++;
                string v = text.Substring(p, e - p);
                return v.StartsWith("\"") || v.StartsWith("'") ? Unquote(v) : v;
            }
        }
        return null;
    }

    // Finds "key = [" and its matching "]".
    bool FindList(string key, out int open, out int close)
    {
        open = close = -1;
        Match m = Regex.Match(mask, @"(?m)^[ \t]*" + key + @"[ \t]*=[ \t]*\[");
        if (!m.Success) return false;
        open = m.Index + m.Length - 1;
        int depth = 0;
        for (int i = open; i < mask.Length; i++)
        {
            if (mask[i] == '[' || mask[i] == '{') depth++;
            else if ((mask[i] == ']' || mask[i] == '}') && --depth == 0) { close = i; return true; }
        }
        throw new InvalidDataException("The config has a list that is never closed, so it was not changed.");
    }

    public bool HasList(string key) { int a, b; return FindList(key, out a, out b); }

    IEnumerable<int[]> Elements(int open, int close)
    {
        int depth = 0, start = open + 1;
        for (int i = open + 1; i <= close; i++)
        {
            char c = mask[i];
            if (i == close || (c == ',' && depth == 0))
            {
                int a = start, b = i;
                while (a < b && char.IsWhiteSpace(mask[a])) a++;
                while (b > a && char.IsWhiteSpace(mask[b - 1])) b--;
                if (b > a) yield return new[] { a, b };
                start = i + 1;
            }
            else if (c == '[' || c == '{') depth++;
            else if (c == ']' || c == '}') depth--;
        }
    }

    static bool IsOurs(string path)
    {
        if (path == null) return false;
        string name = path.Substring(path.LastIndexOfAny(new[] { '/', '\\' }) + 1);
        return name.Equals(Core.Dll, StringComparison.OrdinalIgnoreCase)
            || name.Equals(Core.OldDll, StringComparison.OrdinalIgnoreCase);
    }

    // The entry that is switched on, or else a switched-off one, or null.
    public DllEntry Find(Loader kind)
    {
        DllEntry first = null;
        foreach (DllEntry e in All(kind)) { if (e.Enabled) return e; if (first == null) first = e; }
        return first;
    }

    IEnumerable<DllEntry> All(Loader kind)
    {
        int open, close;
        if (kind == Loader.ModEngine2)
        {
            if (!FindList("external_dlls", out open, out close)) yield break;
            foreach (int[] e in Elements(open, close))
            {
                string p = Unquote(text.Substring(e[0], e[1] - e[0]));
                if (IsOurs(p)) yield return new DllEntry { Start = e[0], End = e[1], Path = p, Enabled = true };
            }
            yield break;
        }
        if (FindList("natives?", out open, out close))
        {
            foreach (int[] e in Elements(open, close))
            {
                string p = Value("path", e[0] + 1, e[1] - 1);
                if (IsOurs(p)) yield return new DllEntry { Start = e[0], End = e[1], Path = p, Enabled = Value("enabled", e[0] + 1, e[1] - 1) != "false" };
            }
            yield break;
        }
        // [[natives]] blocks. A [natives.something] table belongs to the block above it.
        MatchCollection heads = Regex.Matches(mask, @"(?m)^[ \t]*\[\[?[ \t]*([A-Za-z0-9_\-\.]+)[ \t]*\]\]?[^\n]*(\n|\z)");
        for (int i = 0; i < heads.Count; i++)
        {
            string name = heads[i].Groups[1].Value;
            if ((name != "natives" && name != "native") || !heads[i].Value.TrimStart().StartsWith("[[")) continue;
            int body = heads[i].Index + heads[i].Length, n = i + 1;
            int bodyEnd = n < heads.Count ? heads[n].Index : mask.Length;
            string p = Value("path", body, bodyEnd);
            if (!IsOurs(p)) continue;
            while (n < heads.Count && heads[n].Groups[1].Value.StartsWith(name + ".")) n++;
            int end = n < heads.Count ? heads[n].Index : mask.Length;
            while (end > body && char.IsWhiteSpace(mask[end - 1])) end--;      // keep comments that follow the block
            while (end < mask.Length && mask[end] != '\n') end++;
            if (end < mask.Length) end++;
            yield return new DllEntry { Start = heads[i].Index, End = end, Path = p, Enabled = Value("enabled", body, bodyEnd) != "false" };
        }
    }

    public string Add(Loader kind, string path)
    {
        int open, close;
        if (Regex.IsMatch(text, @"(?m)^[ \t]*(\[\[?[ \t]*)?[""'](natives?|external_dlls)[""']"))
            throw new InvalidDataException("This config has an unusual layout, so it was not changed.");
        if (kind == Loader.ModEngine2)
        {
            if (!FindList("external_dlls", out open, out close)) throw new InvalidDataException("The config has no external_dlls list.");
            return Prepend(open, close, "\"" + path.Replace("\\", "\\\\") + "\"");
        }
        if (FindList("natives?", out open, out close)) return Prepend(open, close, "{ path = '" + path + "', optional = true }");
        string nl = text.Contains("\r\n") ? "\r\n" : "\n";
        string key = Regex.IsMatch(mask, @"(?m)^[ \t]*\[\[[ \t]*native[ \t]*\]\]") ? "native" : "natives";
        return text + (text == "" || text.EndsWith("\n") ? "" : nl) + "[[" + key + "]]" + nl + "path = '" + path + "'" + nl + "optional = true" + nl;
    }

    // New entries go first, right after "[", where no comment can swallow them.
    string Prepend(int open, int close, string item)
    {
        bool any = false;
        foreach (int[] e in Elements(open, close)) { any = true; break; }
        return text.Insert(open + 1, any ? item + ", " : item);
    }

    public string Remove(Loader kind, DllEntry e)
    {
        int end = e.End, p = e.End;
        if (mask[e.Start] == 's' || mask[e.Start] == '{')      // list element: take its comma too
        {
            while (p < mask.Length && char.IsWhiteSpace(mask[p])) p++;
            if (p < mask.Length && mask[p] == ',')
            {
                // A comment between the entry and its comma would be lost, so blank only the two pieces.
                if (text.Substring(end, p - end).Trim() != "") return text.Remove(p, 1).Remove(e.Start, end - e.Start);
                end = p + 1;
                while (end < mask.Length && text[end] == ' ') end++;
            }
        }
        return text.Remove(e.Start, end - e.Start);
    }

    public bool IsEldenRingProfile()
    {
        bool named = false;
        for (Match m = Regex.Match(mask, @"\bgame[ \t]*=[ \t]*(s+)"); m.Success; m = m.NextMatch())
        {
            string g = Unquote(text.Substring(m.Groups[1].Index, m.Groups[1].Length)).ToLowerInvariant();
            if (g == "eldenring" || g == "er" || g == "elden-ring") return true;
            named = true;
        }
        return !named;
    }
}

public static class Core
{
    public const string Dll = "skyes_satchel.dll", Comm = "SkyesSatchel";
    // Previous release names. Used only to migrate or remove an older install.
    public const string OldDll = "skyes_item_injector.dll", OldComm = "SkyesItemInjector";

    public static List<Item> LoadItems()
    {
        var list = new List<Item>();
        using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("items.csv"))
        using (var r = new StreamReader(s, Encoding.UTF8))
        {
            string line;
            bool header = false;
            while ((line = r.ReadLine()) != null)
            {
                if (line.StartsWith("#") || line.Trim().Length == 0) continue;
                if (!header) { header = true; continue; }
                int b = line.LastIndexOf(','), a = b > 0 ? line.LastIndexOf(',', b - 1) : -1;
                if (a < 0) continue;
                list.Add(new Item {
                    Name = line.Substring(0, a),
                    Id = uint.Parse(line.Substring(a + 1, b - a - 1), NumberStyles.HexNumber, CultureInfo.InvariantCulture),
                    MaxLevel = int.Parse(line.Substring(b + 1), CultureInfo.InvariantCulture) });
            }
        }
        return list;
    }

    // Strict UTF-8: a file in another encoding is refused rather than damaged.
    public static string ReadConfig(string file)
    {
        try { return new UTF8Encoding(false, true).GetString(File.ReadAllBytes(file)).TrimStart('\uFEFF'); }
        catch (DecoderFallbackException) { throw new InvalidDataException(Path.GetFileName(file) + " is not saved as UTF-8, so it was not changed."); }
    }

    // Swaps the new text in as one step. The first original is kept as .skye-bak.
    static void WriteConfig(string file, string text)
    {
        if ((File.GetAttributes(file) & FileAttributes.ReadOnly) != 0) throw new UnauthorizedAccessException(Path.GetFileName(file) + " is read-only.");
        string temp = file + ".skye-tmp", backup = file + ".skye-bak";
        try
        {
            byte[] old = File.ReadAllBytes(file);
            bool bom = old.Length > 2 && old[0] == 0xEF && old[1] == 0xBB && old[2] == 0xBF;
            File.WriteAllText(temp, text, new UTF8Encoding(bom));
            if (!File.Exists(backup)) File.Copy(file, backup);
            File.Replace(temp, file, null);
        }
        finally { File.Delete(temp); }
    }

    static bool Same(string a, string b)
    {
        return Path.GetFullPath(a).Equals(Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase);
    }

    static string Resolve(Setup s, string entry) { return Path.GetFullPath(Path.Combine(s.Dir, entry.Replace('/', Path.DirectorySeparatorChar))); }

    // Full path of the DLL this setup really loads, or null when it is not installed.
    public static string InstalledDll(Setup s)
    {
        string dll = s.DefaultDll;
        if (s.Kind != Loader.EldenModLoader)
        {
            if (!File.Exists(s.Config)) return null;
            Toml.DllEntry e = new Toml(ReadConfig(s.Config)).Find(s.Kind);
            if (e == null || !e.Enabled) return null;
            dll = Resolve(s, e.Path);
            if (!Path.GetFileName(dll).Equals(Dll, StringComparison.OrdinalIgnoreCase)) return null;
        }
        return File.Exists(dll) ? dll : null;
    }

    public static bool HasLegacyInstall(Setup s)
    {
        string oldDefault = Path.Combine(Path.GetDirectoryName(s.DefaultDll), OldDll);
        if (File.Exists(oldDefault)) return true;
        if (s.Kind == Loader.EldenModLoader || !File.Exists(s.Config)) return false;
        Toml.DllEntry e = new Toml(ReadConfig(s.Config)).Find(s.Kind);
        return e != null && Path.GetFileName(e.Path.Replace('/', Path.DirectorySeparatorChar)).Equals(OldDll, StringComparison.OrdinalIgnoreCase);
    }

    static string RemoveAll(string text, Loader kind)
    {
        for (Toml.DllEntry e; (e = new Toml(text).Find(kind)) != null; ) text = new Toml(text).Remove(kind, e);
        return text;
    }

    static bool FileNameIs(string path, string name)
    {
        return Path.GetFileName(path.Replace('/', Path.DirectorySeparatorChar)).Equals(name, StringComparison.OrdinalIgnoreCase);
    }

    static string EntryFor(Setup s, string target)
    {
        if (Same(target, s.DefaultDll)) return s.Entry;
        if (s.Kind == Loader.ModEngine3)
        {
            string prefix = s.Dir.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar) + Path.DirectorySeparatorChar;
            string rel = target.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)
                ? target.Substring(prefix.Length).Replace('\\', '/')
                : null;
            return string.IsNullOrEmpty(rel) ? target : rel;
        }
        if (Path.GetFileName(s.Config).Equals("config_eldenring.toml", StringComparison.OrdinalIgnoreCase)
            && Same(Path.GetDirectoryName(target), s.Dir))
            return Dll;
        return target;
    }

    static void DeleteDll(string dll, string source)
    {
        if (!File.Exists(dll) || Same(dll, source)) return;
        try { File.Delete(dll); }
        catch (UnauthorizedAccessException) { throw new IOException("Skye's Satchel is in use. Close the game, then try again."); }
        CleanupComm(dll, Comm);
        CleanupComm(dll, OldComm);
    }

    static void CleanupComm(string dll, string folder)
    {
        string comm = Path.Combine(Path.GetDirectoryName(dll), folder);
        foreach (string f in new[] { "request.txt", "request.tmp", "response.txt", "response.tmp", "log.txt" })
            if (File.Exists(Path.Combine(comm, f))) File.Delete(Path.Combine(comm, f));
        if (Directory.Exists(comm) && Directory.GetFileSystemEntries(comm).Length == 0) Directory.Delete(comm);
    }

    static void RemoveLegacyFiles(Setup s, string source, string keep)
    {
        var seen = new List<string>();
        Action<string> consider = delegate(string path)
        {
            if (string.IsNullOrEmpty(path)) return;
            path = Path.GetFullPath(path);
            if (seen.Exists(delegate(string o) { return Same(o, path); })) return;
            seen.Add(path);
            if (keep != null && Same(path, keep)) return;
            DeleteDll(path, source);
        };
        consider(Path.Combine(Path.GetDirectoryName(s.DefaultDll), OldDll));
        if (s.Kind != Loader.EldenModLoader && File.Exists(s.Config))
        {
            foreach (Toml.DllEntry e in AllOurs(s))
                if (FileNameIs(e.Path, OldDll)) consider(Resolve(s, e.Path));
        }
    }

    static IEnumerable<Toml.DllEntry> AllOurs(Setup s)
    {
        Toml toml = new Toml(ReadConfig(s.Config));
        for (Toml.DllEntry e = toml.Find(s.Kind); e != null; )
        {
            yield return e;
            string text = toml.Remove(s.Kind, e);
            toml = new Toml(text);
            e = toml.Find(s.Kind);
        }
    }

    public static void Install(string source, Setup s)
    {
        string target = s.DefaultDll, changed = null, previous = null;
        if (s.Kind != Loader.EldenModLoader)
        {
            string text = ReadConfig(s.Config);
            Toml.DllEntry e = new Toml(text).Find(s.Kind);
            if (e != null && e.Enabled)
            {
                previous = Resolve(s, e.Path);
                target = Path.Combine(Path.GetDirectoryName(previous), Dll);
            }
            else if (e != null && FileNameIs(e.Path, OldDll))
                previous = Resolve(s, e.Path);
            bool alreadyCurrent = e != null && e.Enabled && FileNameIs(e.Path, Dll) && Same(Resolve(s, e.Path), target);
            if (!alreadyCurrent)
            {
                text = RemoveAll(text, s.Kind);                          // drops switched-off and earlier entries
                string entry = EntryFor(s, target);
                changed = new Toml(text).Add(s.Kind, entry);
                Toml.DllEntry check = new Toml(changed).Find(s.Kind);
                if (check == null || !FileNameIs(check.Path, Dll)) throw new InvalidDataException("This config has an unusual layout, so it was not changed.");
            }
        }
        bool existed = File.Exists(target);
        if (!Same(source, target))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(target));
            File.Copy(source, target, true);
        }
        try
        {
            if (changed != null) WriteConfig(s.Config, changed);
            if (previous != null && FileNameIs(previous, OldDll)) DeleteDll(previous, source);
            RemoveLegacyFiles(s, source, target);
        }
        catch { if (!existed) File.Delete(target); throw; }
    }

    // The DLL goes first: if the game still has it open, nothing has been changed yet.
    public static void Uninstall(string source, Setup s)
    {
        string dll = s.DefaultDll;
        string oldDll = Path.Combine(Path.GetDirectoryName(dll), OldDll);
        // Only the copy Install made is deleted, and only when no other profile in this folder still loads it.
        if (File.Exists(dll) && !Same(dll, source) && !UsedByAnother(s, dll))
            DeleteDll(dll, source);
        if (File.Exists(oldDll) && !Same(oldDll, source) && !UsedByAnother(s, oldDll))
            DeleteDll(oldDll, source);
        if (s.Kind == Loader.EldenModLoader) return;
        string old = ReadConfig(s.Config), text = RemoveAll(old, s.Kind);
        if (text != old) WriteConfig(s.Config, text);
        RemoveLegacyFiles(s, source, null);
    }

    static bool UsedByAnother(Setup s, string dll)
    {
        if (s.Kind == Loader.EldenModLoader) return false;
        foreach (string f in Directory.GetFiles(s.Dir))
        {
            Setup other = Same(f, s.Config) ? null : TryFrom(f);
            string used = other == null || other.Kind == Loader.EldenModLoader ? null : InstalledDll(other);
            if (used != null && Same(used, dll)) return true;
        }
        return false;
    }

    static string CommDir(string dll) { return Path.Combine(Path.GetDirectoryName(dll), Comm); }

    // Request is "hexId,quantity,nonce"; the DLL answers "nonce,OK" or "nonce,ERR:reason".
    public static void Send(string dll, uint id, int qty, string nonce)
    {
        string comm = CommDir(dll), temp = Path.Combine(comm, "request.tmp"), request = Path.Combine(comm, "request.txt");
        Directory.CreateDirectory(comm);
        File.Delete(Path.Combine(comm, "response.txt"));
        File.Delete(request);
        File.WriteAllText(temp, id.ToString("X8") + "," + qty + "," + nonce);
        File.Move(temp, request);      // the DLL never sees half a request
    }

    public static string Poll(string dll, string nonce)
    {
        string f = Path.Combine(CommDir(dll), "response.txt");
        try
        {
            if (!File.Exists(f)) return null;
            string t = File.ReadAllText(f).Trim();
            return t.StartsWith(nonce + ",", StringComparison.Ordinal) ? t.Substring(nonce.Length + 1) : null;
        }
        catch (IOException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    // Withdraws an unread request so the item cannot arrive later. False means the game already took it.
    public static bool Cancel(string dll)
    {
        string f = Path.Combine(CommDir(dll), "request.txt");
        try { if (!File.Exists(f)) return false; File.Delete(f); return true; }
        catch (IOException) { return false; }
        catch (UnauthorizedAccessException) { return false; }
    }

    static Setup TryFrom(string file)
    {
        try { return Setup.From(file); }
        catch (IOException) { return null; }
        catch (InvalidDataException) { return null; }
        catch (UnauthorizedAccessException) { return null; }
    }

    public static string GameExe(Setup s)
    {
        foreach (string sub in new[] { "", "Game", "../Game", "..", "../.." })
        {
            string f = Path.GetFullPath(Path.Combine(s.Dir, sub, "eldenring.exe"));
            if (File.Exists(f)) return f;
        }
        foreach (string g in SteamGameFolders())
        {
            string f = Path.Combine(g, "Game", "eldenring.exe");
            if (File.Exists(f)) return f;
        }
        return null;
    }

    static void Scan(string dir, int depth, List<Setup> found)
    {
        if (!Directory.Exists(dir)) return;
        try
        {
            foreach (string f in Directory.GetFiles(dir))
            {
                string n = Path.GetFileName(f).ToLowerInvariant();
                if (!n.EndsWith(".me3") && !(n.StartsWith("config_eldenring") && n.EndsWith(".toml")) && n != "mod_loader_config.ini") continue;
                Setup s = TryFrom(f);
                if (s != null && !found.Exists(delegate(Setup o) { return Same(o.Config, s.Config); })) found.Add(s);
            }
            if (depth > 0) foreach (string d in Directory.GetDirectories(dir)) Scan(d, depth - 1, found);
        }
        catch (UnauthorizedAccessException) { }
        catch (IOException) { }
    }

    public static List<Setup> FindSetups()
    {
        var found = new List<Setup>();
        Scan(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrowdControl-Apps", "ModEngine3"), 2, found);
        Scan(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "garyttierney", "me3", "config", "profiles"), 2, found);
        foreach (string g in SteamGameFolders()) Scan(g, 2, found);
        return found;
    }

    public static IEnumerable<string> SteamGameFolders()
    {
        var steam = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string;
        if (steam == null) yield break;
        var libs = new List<string> { steam };
        string vdf = Path.Combine(steam, "steamapps", "libraryfolders.vdf");
        if (File.Exists(vdf))
            foreach (Match m in Regex.Matches(File.ReadAllText(vdf), "\"path\"\\s*\"([^\"]+)\""))
                libs.Add(m.Groups[1].Value.Replace(@"\\", @"\"));
        foreach (string l in libs)
        {
            string g = Path.Combine(l, "steamapps", "common", "ELDEN RING");
            if (Directory.Exists(g)) yield return g;
        }
    }

    public static int CopyTree(string from, string to)
    {
        int n = 0;
        Directory.CreateDirectory(to);
        foreach (string f in Directory.GetFiles(from)) { File.Copy(f, Path.Combine(to, Path.GetFileName(f)), false); n++; }
        foreach (string d in Directory.GetDirectories(from)) n += CopyTree(d, Path.Combine(to, Path.GetFileName(d)));
        return n;
    }
}

public class MainForm : Form
{
    readonly List<Item> all = Core.LoadItems();
    readonly TextBox search = new TextBox { Dock = DockStyle.Fill };
    readonly ComboBox category = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 130 };
    readonly ListView list = new ListView { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, HideSelection = false, MultiSelect = false, VirtualMode = true };
    readonly NumericUpDown level = new NumericUpDown { Width = 60 };
    readonly NumericUpDown qty = new NumericUpDown { Width = 70, Minimum = 1, Maximum = 999, Value = 1 };
    readonly Button give = new Button { Text = "Give to inventory", AutoSize = true };
    readonly Label where = new Label { AutoSize = true, Margin = new Padding(3, 8, 3, 6) };
    readonly Label status = new Label { Dock = DockStyle.Bottom, Height = 44, Padding = new Padding(8, 6, 8, 4) };
    readonly System.Windows.Forms.Timer timer = new System.Windows.Forms.Timer { Interval = 100 };
    List<Item> shown = new List<Item>();
    readonly ComboBox setups = new ComboBox { DropDownStyle = ComboBoxStyle.DropDownList, Width = 640 };
    Setup setup;
    string nonce, pending;    // pending = the DLL a request was sent to
    int waited;

    static string SettingsFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SkyesSatchel", "setup.txt"); } }
    static string OldSettingsFile { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), Core.OldComm, "setup.txt"); } }

    public MainForm()
    {
        Text = "Skye's Satchel";
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(820, 600);
        MinimumSize = new Size(700, 420);
        StartPosition = FormStartPosition.CenterScreen;

        category.Items.AddRange(new object[] { "All", "Weapons", "Armor", "Talismans", "Goods", "Ashes of War" });
        category.SelectedIndex = 0;
        list.Columns.Add("Item", 430); list.Columns.Add("Category", 120); list.Columns.Add("Upgrade", 100); list.Columns.Add("ID", 100);
        list.RetrieveVirtualItem += delegate(object s, RetrieveVirtualItemEventArgs e)
        {
            Item i = shown[e.ItemIndex];
            e.Item = new ListViewItem(new[] { i.Name, i.Category, i.MaxLevel == 0 ? "" : "max +" + i.MaxLevel, i.Id.ToString("X8") });
        };

        var top = new TableLayoutPanel { Dock = DockStyle.Top, ColumnCount = 3, RowCount = 1, AutoSize = true, Padding = new Padding(6) };
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
        top.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
        top.Controls.Add(Cap("Search"), 0, 0); top.Controls.Add(search, 1, 0); top.Controls.Add(category, 2, 0);

        var act = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6, 4, 6, 0) };
        act.Controls.AddRange(new Control[] { Cap("Upgrade +"), level, Cap("Quantity"), qty, give });

        var bar = new FlowLayoutPanel { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(6, 0, 6, 0) };
        bar.Controls.AddRange(new Control[] { Cap("Mod setup"), setups, Btn("Browse...", Browse), Btn("Install", DoInstall), Btn("Uninstall", DoUninstall), Btn("Back up saves", Backup) });
        bar.SetFlowBreak(bar.Controls[2], true);
        bar.SetFlowBreak(bar.Controls[5], true);
        bar.Controls.Add(where);

        Controls.Add(list); Controls.Add(top); Controls.Add(act); Controls.Add(bar); Controls.Add(status);

        search.TextChanged += delegate { Filter(); };
        category.SelectedIndexChanged += delegate { Filter(); };
        list.SelectedIndexChanged += delegate { UpdateChoice(); };
        list.DoubleClick += delegate { Give(); };
        give.Click += delegate { Give(); };
        timer.Tick += delegate { Tick(); };
        FormClosing += delegate { if (pending != null) Core.Cancel(pending); };

        setups.SelectedIndexChanged += delegate { setup = setups.SelectedItem as Setup; SaveChoice(); ShowSetup(); };
        FindAll();
        Filter();
        if (setup == null) ShowSetup();
        status.Text = all.Count + " items, all from version 1.04. Offline use only; back up your saves first.";
    }

    static Label Cap(string t) { return new Label { Text = t, AutoSize = true, Margin = new Padding(3, 7, 3, 3) }; }
    static Button Btn(string t, Action a) { var b = new Button { Text = t, AutoSize = true }; b.Click += delegate { a(); }; return b; }

    void FindAll()
    {
        List<Setup> found;
        Setup saved = null;
        try { found = Core.FindSetups(); } catch (Exception) { found = new List<Setup>(); }
        try
        {
            if (File.Exists(SettingsFile)) saved = Setup.From(File.ReadAllText(SettingsFile).Trim());
            else if (File.Exists(OldSettingsFile)) saved = Setup.From(File.ReadAllText(OldSettingsFile).Trim());
        }
        catch (Exception) { }
        foreach (Setup s in found) setups.Items.Add(s);
        if (saved != null) Select(saved);
        else if (found.Count == 1) setups.SelectedIndex = 0;   // with several, the user must choose
    }

    void Select(Setup s)
    {
        foreach (object o in setups.Items)
            if (((Setup)o).Config.Equals(s.Config, StringComparison.OrdinalIgnoreCase)) { setups.SelectedItem = o; return; }
        setups.Items.Add(s);
        setups.SelectedItem = s;
    }

    void SaveChoice()
    {
        if (setup == null) return;
        try { Directory.CreateDirectory(Path.GetDirectoryName(SettingsFile)); File.WriteAllText(SettingsFile, setup.Config); } catch (Exception) { }
    }

    Item Selected { get { return list.SelectedIndices.Count == 1 ? shown[list.SelectedIndices[0]] : null; } }

    void Filter()
    {
        string[] words = search.Text.Split(new[] { ' ' }, StringSplitOptions.RemoveEmptyEntries);
        string cat = (string)category.SelectedItem;
        list.SelectedIndices.Clear();
        shown = all.FindAll(delegate(Item i)
        {
            if (cat != "All" && i.Category != cat) return false;
            foreach (string w in words) if (i.Name.IndexOf(w, StringComparison.OrdinalIgnoreCase) < 0) return false;
            return true;
        });
        list.VirtualListSize = shown.Count;
        list.Invalidate();
        if (shown.Count > 0) list.SelectedIndices.Add(0);
        UpdateChoice();
    }

    void UpdateChoice()
    {
        Item i = Selected;
        level.Maximum = i == null ? 0 : i.MaxLevel;
        level.Enabled = i != null && i.MaxLevel > 0;
        qty.Enabled = i != null && i.Stackable;
        if (!qty.Enabled) qty.Value = 1;
        give.Enabled = i != null && pending == null;
    }

    static string Build(string exe) { return exe == null ? null : (FileVersionInfo.GetVersionInfo(exe).FileVersion ?? "unknown"); }

    static bool Is104(string v) { return v != null && v.StartsWith("1.4.", StringComparison.Ordinal); }

    void ShowSetup()
    {
        if (setup == null)
        {
            where.Text = setups.Items.Count > 1 ? "Several mod setups found. Pick the one you start the game with." : "Pick your .me3 profile or Mod Engine 2 .toml with \"Browse...\".";
            return;
        }
        try
        {
            string exe = Core.GameExe(setup), v = Build(exe);
            where.Text = "Satchel: " + (Core.InstalledDll(setup) != null ? "installed in this setup" : Core.HasLegacyInstall(setup) ? "an earlier install is present; press Install to update" : "not installed in this setup")
                + "\r\nGame found: " + (exe == null ? "none" : v + (Is104(v) ? "" : "  (does not look like 1.04)") + "  " + exe);
        }
        catch (Exception e) { where.Text = "Could not read this setup: " + e.Message; }
    }

    void Browse()
    {
        using (var d = new OpenFileDialog { Title = "Pick the setup you start the game with", Filter = "Mod setups|*.me3;*.toml;mod_loader_config.ini|All files|*.*" })
        {
            string cc = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "CrowdControl-Apps", "ModEngine3");
            if (Directory.Exists(cc)) d.InitialDirectory = cc;
            if (d.ShowDialog(this) != DialogResult.OK) return;
            Try(delegate
            {
                Setup s = Setup.From(d.FileName);
                if (s == null) MessageBox.Show(this, "That file is not an Elden Ring .me3 profile, a Mod Engine 2 .toml with an external_dlls line, or an Elden Mod Loader install.", Text);
                else Select(s);
            });
        }
    }

    void Try(Action a)
    {
        try { a(); }
        catch (Exception e) { MessageBox.Show(this, e.Message, Text, MessageBoxButtons.OK, MessageBoxIcon.Warning); }
    }

    static string SourceDll { get { return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, Core.Dll); } }

    void DoInstall()
    {
        if (setup == null) { MessageBox.Show(this, "Pick your mod setup first.", Text); return; }
        if (!File.Exists(SourceDll)) { MessageBox.Show(this, Core.Dll + " must be next to this program.", Text); return; }
        Try(delegate
        {
            string exe = Core.GameExe(setup), v = Build(exe);
            string warn = Is104(v) ? "" : "WARNING: could not confirm version 1.04 (found: " + (v ?? "no eldenring.exe") + ").\r\n\r\n";
            if (MessageBox.Show(this, warn + "Add Skye's Satchel to\r\n" + setup + "?\r\n\r\nThe first original config is kept as .skye-bak.", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            Core.Install(SourceDll, setup);
            status.Text = "Installed. Restart the game the way you normally start this setup, then load a character.";
        });
        ShowSetup();
    }

    void DoUninstall()
    {
        if (setup == null) return;
        if (MessageBox.Show(this, "Remove Skye's Satchel from\r\n" + setup + "?", Text, MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        Try(delegate { Core.Uninstall(SourceDll, setup); status.Text = "Removed. Your other mods were left alone."; });
        ShowSetup();
    }

    void Backup()
    {
        string root = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), src = Path.Combine(root, "EldenRing");
        if (!Directory.Exists(src)) { MessageBox.Show(this, "No save folder at " + src, Text); return; }
        string dst = Path.Combine(root, "EldenRing-backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss"));
        Try(delegate { int n = Core.CopyTree(src, dst); status.Text = "Backed up " + n + " files to " + dst; });
    }

    void Give()
    {
        Item i = Selected;
        if (i == null || pending != null) return;
        Try(delegate
        {
            string dll = setup == null ? null : Core.InstalledDll(setup);
            if (dll == null) { MessageBox.Show(this, "Pick your mod setup and press Install first.", Text); return; }
            nonce = DateTime.UtcNow.Ticks.ToString(CultureInfo.InvariantCulture);
            Core.Send(dll, i.IdAt((int)level.Value), (int)qty.Value, nonce);
            pending = dll; waited = 0; give.Enabled = false;
            status.Text = "Sending " + i.Name + "...";
            timer.Start();
        });
    }

    void Tick()
    {
        string r = Core.Poll(pending, nonce);
        if (r == null && ++waited < 60) return;
        timer.Stop();
        bool unread = r == null && Core.Cancel(pending);
        pending = null;
        give.Enabled = Selected != null;
        status.Text = r == "OK" ? "Done. The item should be in your inventory."
            : r == null && !unread ? "The game took the request but has not confirmed it. Check your inventory before you try again."
            : r == null ? "No answer. Start the game from this setup after installing, and load a character first. Details: " + Core.Comm + "\\log.txt"
            : "Refused: " + (r.StartsWith("ERR:") ? r.Substring(4) : r);
    }

    [STAThread]
    public static void Main()
    {
        bool first, oldFree;
        using (new Mutex(true, "SkyesSatchel", out first))    // two windows would cancel each other's requests
        {
            if (!first) { MessageBox.Show("Skye's Satchel is already open."); return; }
            using (new Mutex(true, Core.OldComm, out oldFree))
            {
                if (!oldFree) { MessageBox.Show("Close the previous version, then open Skye's Satchel."); return; }
                Run();
            }
        }
    }

    static void Run()
    {
        Application.EnableVisualStyles();
        Application.SetCompatibleTextRenderingDefault(false);
        Application.Run(new MainForm());
    }
}
}
