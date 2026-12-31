using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace Alrauna.Amuse.Editor.Build
{
    // The avatar key chooses a private local file. Grants contain no Unity handles or names.
    internal sealed class CompilerPermissions
    {
        [Serializable] internal struct Grant
        {
            public string Scope;
            public bool SimplerFallback;
            public int MaxDroppedMips;
            public StreamingImpact Impact;
            public long Exposure;
        }
        [Serializable] private sealed class Data
        {
            public int Version;
            public Grant[] Entries;
        }
        private readonly Dictionary<string,Grant> grants = new(StringComparer.Ordinal);
        private readonly string file;
        internal bool Invalid { get; private set; }
        internal string Revision { get; private set; }
        internal IEnumerable<Grant> Entries => grants.Values;
        internal static string FileName(string avatar) => Path.ChangeExtension(CompilerHistory.FileName(avatar),"permissions.json");
        internal CompilerPermissions(string avatar)
        {
            if (string.IsNullOrEmpty(avatar)) return;
            file = FileName(avatar);
            if (!File.Exists(file)) return;
            try
            {
                string json = File.ReadAllText(file);
                Revision = Hash128.Compute(json).ToString();
                Data data;
                try { data = JsonUtility.FromJson<Data>(json); }
                catch (ArgumentException) { Invalid = true; return; }
                if (data?.Version is not (1 or 2) || data.Entries == null) { Invalid = true; return; }
                foreach (var g in data.Entries)
                    if (data.Version == 1 && g.SimplerFallback || !Valid(g) || !grants.TryAdd(g.Scope,g)) { grants.Clear(); Invalid = true; return; }
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Invalid = true; }
        }
        private static bool Valid(Grant g) => g.Scope?.Length == 32 && g.Scope.All(Uri.IsHexDigit) &&
            g.MaxDroppedMips is >= 0 and <= 2 && g.Impact is >= StreamingImpact.Preserved and <= StreamingImpact.Lost &&
            (g.Impact == StreamingImpact.Preserved ? g.Exposure == 0 : g.Exposure > 0);
        internal bool Allows(Grant request) => !Invalid && Valid(request) && grants.TryGetValue(request.Scope,out var limit) &&
            limit.SimplerFallback == request.SimplerFallback && limit.MaxDroppedMips >= request.MaxDroppedMips && limit.Impact == request.Impact && limit.Exposure >= request.Exposure;
        internal bool Current => file != null && !Invalid && (File.Exists(file) ? Hash128.Compute(File.ReadAllText(file)).ToString() : null) == Revision;
        internal void Update(IEnumerable<Grant> selected, string revoke = null)
        {
            if (!Current) throw new InvalidOperationException("Texture permissions changed or are unreadable. Review again.");
            var next = new Dictionary<string,Grant>(grants);
            if (revoke == "*") next.Clear();
            else if (revoke != null) next.Remove(revoke);
            foreach (var grant in selected)
            {
                if (!Valid(grant)) throw new InvalidOperationException("Invalid texture approval.");
                next[grant.Scope] = grant;
            }
            string json = JsonUtility.ToJson(new Data { Version = 2, Entries = next.Values.OrderBy(g => g.Scope,StringComparer.Ordinal).ToArray() });
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            string temp = file + "." + Guid.NewGuid().ToString("N");
            try
            {
                File.WriteAllText(temp,json);
                if (!Current) throw new InvalidOperationException("Texture permissions changed. Review again.");
                if (File.Exists(file)) File.Replace(temp,file,null); else File.Move(temp,file);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
            grants.Clear();
            foreach (var pair in next) grants.Add(pair.Key,pair.Value);
            Revision = Hash128.Compute(json).ToString();
            CompilerTargetCheck.Revoke();
        }
    }
}
