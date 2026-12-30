using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Security.Cryptography;
using System.Text;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using Mono.Cecil;
using Mono.Cecil.Cil;

namespace HybridDebug
{
    internal static class Symbols
    {
        internal static string Hash(byte[] bytes)
        {
            using var sha = SHA256.Create();
            return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "").ToLowerInvariant();
        }

        internal static Dictionary<string,byte[]> Collect(string directory, IEnumerable<string> names)
        {
            var result = new Dictionary<string,byte[]>();
            foreach (var name in names)
            {
                if (string.IsNullOrWhiteSpace(name) || name.IndexOfAny(new[]{'/', '\\', ':'}) >= 0)
                    throw new InvalidDataException("Invalid assembly name: " + name);
                var dll = File.ReadAllBytes(Path.Combine(directory, name + ".dll"));
                var pdb = File.ReadAllBytes(Path.Combine(directory, name + ".pdb"));
                using var module = ModuleDefinition.ReadModule(new MemoryStream(dll));
                var entry = module.GetDebugHeader().Entries.Single(x => x.Directory.Type == ImageDebugType.CodeView);
                using var reader = new BinaryReader(new MemoryStream(pdb));
                if (module.Assembly.Name.Name != name || entry.Data.Length < 24 ||
                    BitConverter.ToUInt32(entry.Data, 0) != 0x53445352 || reader.ReadUInt32() != 0x424a5342)
                    throw new InvalidDataException("Expected Portable PDB: " + name);
                reader.BaseStream.Position = 12;
                int version = reader.ReadInt32();
                reader.BaseStream.Position = 18 + version;
                int streams = reader.ReadUInt16();
                bool match = false;
                for (int i = 0; i < streams; ++i)
                {
                    uint offset = reader.ReadUInt32();
                    uint size = reader.ReadUInt32();
                    var key = new StringBuilder();
                    byte b;
                    while ((b = reader.ReadByte()) != 0 && key.Length < 32) key.Append((char)b);
                    reader.BaseStream.Position = (reader.BaseStream.Position + 3) & ~3L;
                    if (key.ToString() != "#Pdb") continue;
                    reader.BaseStream.Position = offset;
                    match = size >= 20 && reader.ReadBytes(16).SequenceEqual(entry.Data.Skip(4).Take(16))
                        && reader.ReadUInt32() == unchecked((uint)entry.Directory.TimeDateStamp);
                    break;
                }
                if (!match || pdb.Length > 134217728) throw new InvalidDataException("Symbol mismatch: " + name);
                result.Add(Hash(dll) + ".pdb", pdb);
            }
            if (result.Count == 0) throw new InvalidDataException("No hot update assemblies");
            return result;
        }
    }

    internal sealed class ExportPatch
    {
        readonly string root, payload, platform, state, native, symbolDir;
        readonly JObject edits;
        readonly string bridgeFolder;
        const string Java = "unityLibrary/src/main/java/dev/hybriddebug/PdbReader.java";
        const string Reader = "libil2cpp/icalls/mscorlib/System/PortableSymbols.inl";
        const string Bridge = "libil2cpp/vm-utils/HybridSymbols.inl";
        static bool Digest(string s) => s != null && s.Length == 64 && s.All(c => "0123456789abcdef".Contains(c));
        readonly Dictionary<string,byte[]> before = new Dictionary<string,byte[]>();
        readonly Dictionary<string,byte[]> after = new Dictionary<string,byte[]>();
        readonly Dictionary<string,string[]> installed;
        readonly Dictionary<string,string[]> planned = new Dictionary<string,string[]>();
        readonly Dictionary<string,byte[]> blobs = new Dictionary<string,byte[]>();
        static readonly Encoding Utf8 = new UTF8Encoding(false, true);

        internal ExportPatch(string export, string sourceFolder, string target)
        {
            root = Path.GetFullPath(export).TrimEnd(Path.DirectorySeparatorChar);
            platform = target;
            payload = sourceFolder;
            if (!Directory.Exists(root) || !Path.GetFileName(root).StartsWith("HybridDebug-",StringComparison.Ordinal)
                || !new[]{"Windows","Android","iOS"}.Contains(platform))
                throw new InvalidDataException("Expected dedicated HybridDebug-* source export");
            native = (target == "Android" ? "unityLibrary/src/main/" : "") + "Il2CppOutputProject/IL2CPP/";
            state = root + ".hybrid-debug";
            CheckPath(root);
            CheckPath(state);
            string manifest = Safe(state,"installed.json");
            if (File.Exists(Safe(state,"pending.json"))) throw new IOException("Incomplete patch: preserve export and use a clean directory");
            installed = File.Exists(manifest) ? JsonConvert.DeserializeObject<Dictionary<string,string[]>>(File.ReadAllText(manifest)) :
                new Dictionary<string,string[]>();
            symbolDir = platform == "Android" ? "unityLibrary/src/main/assets/HybridDebug/" :
                platform == "iOS" ? "Data/Raw/HybridDebug/" : "build/bin/x64/Release/HybridDebug/";
            edits = JObject.Parse(File.ReadAllText(Path.Combine(payload,"edits.json")));
            if (platform == "Android")
                edits.Merge(JObject.Parse(File.ReadAllText(Path.Combine(payload,"android.json"))));
            bridgeFolder = payload;
            // Keep the original rule set on restore, even when the file on disk was edited.
            const string interpreter = "libil2cpp/hybridclr/interp/Interpreter.cpp";
            bool v10 = installed.Count != 0 ? installed.ContainsKey(native + interpreter)
                : File.Exists(Safe(root, native + interpreter));
            if (v10)
            {
                if (platform != "Windows" && platform != "Android")
                    throw new InvalidDataException("HybridCLR 10.0.0 debug exports require Windows x64 or Android ARM64");
                bridgeFolder = Path.Combine(payload, "HybridCLR-10.0.0");
                foreach (var old in edits.Properties().Where(p => p.Name.StartsWith("libil2cpp/hybridclr/", StringComparison.Ordinal)).ToList())
                    old.Remove();
                foreach (var rule in JObject.Parse(File.ReadAllText(Path.Combine(bridgeFolder,"edits.json"))).Properties())
                    edits[rule.Name] = rule.Value;
            }
            var folder = Safe(root,symbolDir.TrimEnd('/'));
            if (Directory.Exists(folder))
                foreach (var file in Directory.EnumerateFileSystemEntries(folder))
                    if (!installed.ContainsKey(symbolDir+Path.GetFileName(file)))
                        throw new IOException("Unowned symbol: " + file);
            foreach (var pair in installed)
            {
                string key = pair.Key;
                bool source = key.StartsWith(native,StringComparison.Ordinal) && edits[key.Substring(native.Length)] != null;
                bool owned = key == native+Reader || key == native+Bridge || (platform=="Android" && key==Java) ||
                    (key.StartsWith(symbolDir,StringComparison.Ordinal) && key.Length==symbolDir.Length+68 &&
                     Digest(key.Substring(symbolDir.Length,64)) && key.EndsWith(".pdb",StringComparison.Ordinal));
                if (pair.Value == null || pair.Value.Length != 2 || !Digest(pair.Value[1]) ||
                    !(source ? Digest(pair.Value[0]) : owned && pair.Value[0] == null))
                    throw new IOException("Invalid patch manifest: " + key);
                var current = Read(pair.Key);
                if (current == null || Symbols.Hash(current) != pair.Value[1]) throw new IOException("Local edits: " + pair.Key);
                var original = Original(key);
                if (source) ValidateSource(key,original,edits[key.Substring(native.Length)]);
            }
            if (installed.Count != 0 && (!installed.ContainsKey(native+Reader) || !installed.ContainsKey(native+Bridge)
                || (platform=="Android" && !installed.ContainsKey(Java)) || edits.Properties().Any(r=>!installed.ContainsKey(native+r.Name))))
                throw new IOException("Incomplete manifest; use a fresh export");
        }

        static string ValidateSource(string key,byte[] bytes,JToken rule)
        {
            string lf = Utf8.GetString(bytes).Replace("\r\n","\n");
            if (!new[]{lf,lf.Replace("\n","\r\n")}.Any(t => Symbols.Hash(Utf8.GetBytes(t)) == (string)rule[0]))
                throw new IOException("Unknown source version: " + key);
            return lf;
        }

        static void CheckPath(string path)
        {
            for (string p = path; p != null; p = Path.GetDirectoryName(p))
                if ((File.Exists(p) || Directory.Exists(p)) && (File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked path: " + p);
        }

        static string Safe(string folder,string key)
        {
            if (key.Split('/').Any(s => s == "" || s == "." || s == ".." || s.Contains(":") || s.Contains("\\")))
                throw new IOException("Invalid patch path: " + key);
            string path = Path.GetFullPath(Path.Combine(folder,key));
            if (!path.StartsWith(folder + Path.DirectorySeparatorChar,StringComparison.Ordinal)) throw new IOException(path);
            CheckPath(path);
            return path;
        }

        byte[] Read(string key)
        {
            string path = Safe(root,key);
            return File.Exists(path) ? File.ReadAllBytes(path) : null;
        }

        byte[] Original(string key)
        {
            if (!before.ContainsKey(key)) before.Add(key,Read(key));
            if (!installed.TryGetValue(key,out var record)) return before[key];
            if (record[0] == null) return null;
            var bytes = File.ReadAllBytes(Safe(state,record[0]));
            if (Symbols.Hash(bytes) != record[0]) throw new IOException("Backup mismatch: " + key);
            return bytes;
        }

        void Stage(string key, byte[] bytes, bool existing = false)
        {
            var original = Original(key);
            if (!existing && original != null) throw new IOException("Unowned file: " + key);
            string hash = original == null ? null : Symbols.Hash(original);
            if (hash != null) blobs[hash] = original;
            planned.Add(key,new[]{hash,Symbols.Hash(bytes)});
            after.Add(key,bytes);
        }

        internal int Run(Dictionary<string,byte[]> symbols, bool check = false, bool restore = false)
        {
            if (!restore)
            {
                if (platform == "Android") Stage(Java,File.ReadAllBytes(Path.Combine(payload,"PdbReader.java")));
                foreach (var rule in edits.Properties())
                {
                    string key = native + rule.Name;
                    var bytes = Original(key) ?? throw new FileNotFoundException(key);
                    var text = Utf8.GetString(bytes);
                    var lf = ValidateSource(key,bytes,rule.Value);
                    var lines = lf.Split('\n').Select(l => l+"\n").ToList();
                    lines[lines.Count-1] = lines.Last().TrimEnd('\n');
                    var ops = (JArray)rule.Value[1].DeepClone();
                    if (key.EndsWith("/AppDomain.cpp",StringComparison.Ordinal))
                    {
                        string reader = platform == "iOS" ? "IosSymbols.inl" : platform+".inl";
                        Stage(native+Reader,File.ReadAllBytes(Path.Combine(payload,reader)));
                    }
                    if (key.EndsWith("/AppDomain.cpp",StringComparison.Ordinal) && bridgeFolder == payload)
                    {
                        ops[0][2] = (string)ops[0][2] + "#include \"PortableSymbols.inl\"\n";
                        string fn = platform == "iOS" ? "hybridIosSymbols" : "hybridReadSymbols";
                        ops.Insert(1,new JArray(188,188,@"        std::vector<char> portableSymbols;
        if (!rawSymbolStore && "+fn+@"(
                il2cpp::vm::Array::GetFirstElementAddress(rawAssembly),
                il2cpp::vm::Array::GetByteLength(rawAssembly), portableSymbols))
        {
            rawSymbolStoreBytes = portableSymbols.data();
            rawSymbolStoreLength = portableSymbols.size();
        }
"));
                    }
                    foreach (var op in ops.Reverse())
                    {
                        int start = (int)op[0];
                        lines.RemoveRange(start,(int)op[1]-start);
                        lines.Insert(start,(string)op[2]);
                    }
                    var output = string.Concat(lines);
                    Stage(key,Utf8.GetBytes(text.Contains("\r\n") ? output.Replace("\n","\r\n") : output),true);
                }
                Stage(native+Bridge,File.ReadAllBytes(Path.Combine(bridgeFolder,"HybridSymbols.inl")));
                if (symbols == null || symbols.Count == 0) throw new InvalidDataException("Missing symbols");
                foreach (var file in symbols) Stage(symbolDir+file.Key,file.Value);
            }
            foreach (var key in installed.Keys)
                if (!after.ContainsKey(key)) after.Add(key,Original(key));
            var changed = after.Keys.Where(k => !Equal(before[k],after[k])).ToList();
            if (check || changed.Count == 0) return changed.Count;
            Directory.CreateDirectory(state);
            var pending = Safe(state,"pending.json");
            var manifest = Safe(state,"installed.json");
            foreach (var pair in blobs)
            {
                var path = Safe(state,pair.Key);
                if (!File.Exists(path)) Create(path,pair.Value);
                if (Symbols.Hash(File.ReadAllBytes(path)) != pair.Key) throw new IOException("Invalid backup");
            }
            Create(pending,Utf8.GetBytes(JsonConvert.SerializeObject(planned)));
            var done = new Stack<string>();
            try
            {
                foreach (var key in changed)
                {
                    if (!Equal(Read(key),before[key])) throw new IOException("Concurrent edit: "+key);
                    Replace(Safe(root,key),after[key]);
                    done.Push(key);
                }
                if (restore) File.Delete(manifest);
                else Replace(manifest,File.ReadAllBytes(pending));
            }
            catch
            {
                foreach (string key in done)
                {
                    if (!Equal(Read(key),after[key])) throw new IOException("Rollback conflict: "+key);
                    Replace(Safe(root,key),before[key]);
                }
                File.Delete(pending);
                throw;
            }
            File.Delete(pending);
            return changed.Count;
        }

        static bool Equal(byte[] a,byte[] b) => a == b || (a != null && b != null && a.SequenceEqual(b));
        static void Create(string path,byte[] data)
        {
            using var stream = new FileStream(path,FileMode.CreateNew,FileAccess.Write);
            stream.Write(data,0,data.Length);
        }
        static void Replace(string path,byte[] data)
        {
            if (data == null) { File.Delete(path); return; }
            Directory.CreateDirectory(Path.GetDirectoryName(path));
            string temp = path + "." + Guid.NewGuid().ToString("N");
            try
            {
                Create(temp,data);
                if (File.Exists(path)) File.Replace(temp,path,null);
                else File.Move(temp,path);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
    }
}

