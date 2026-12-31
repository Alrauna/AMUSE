using System;
using System.IO;
using System.Linq;
using Alrauna.Amuse.Editor.Build;
using NUnit.Framework;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    public sealed class CompilerHistoryTests
    {
        [Test]
        public void PartialHistoryKeepsDecisionsButNotResourceIdentitiesOrPhantomArms()
        {
            var key = Guid.NewGuid().ToString();
            var file = CompilerHistory.FileName(key);
            try
            {
                var unknown = new CompilerSdkStats { Slots = -1, Gaps = MeasurementGap.MissingSlotCount |
                    MeasurementGap.MissingRank | MeasurementGap.UnknownTextureSize };
                unknown.UnknownTextures = new() { (UnityEngine.Hash128.Compute("private"), default) };
                var result = new CompilerComparisonResult { Fingerprint = "input",
                    Control = new CompilerArm { Stats = new CompilerSdkStats { Slots = 0, Rank = "Good" } },
                    Options = new[] { new CompilerArm { Layout = "first", Stats = unknown } } };
                result.Choose();
                CompilerHistory.Save(key, result);
                result.Options = new[] { result.Options[0], new CompilerArm { Layout = "second", Stats = unknown } };
                result.Choose();
                CompilerHistory.Save(key, result);
                var history = CompilerHistory.Load(key);
                Assert.That(history[1].Options, Has.Length.EqualTo(1));
                Assert.That(history[0].Options[1].Stats.Gaps, Is.EqualTo(unknown.Gaps));
                Assert.That(history[0].Options[0].Stats.UnknownTextures, Is.Null);
                Assert.That(history[0].Selected.Stats.Slots, Is.Zero);
                Assert.That(history[0].Options[0].Decision, Is.EqualTo("Cannot compare SDK slots."));
                Assert.That(File.ReadAllText(file), Does.Not.Contain("UnknownTextures"));
                Assert.Throws<InvalidOperationException>(() => CompilerTargetCheck.UseOnce(null, history[0]));
                unknown.Gaps = MeasurementGap.MissingSlotCount;
                CompilerHistory.Save(key, result);
                Assert.Throws<InvalidDataException>(() => CompilerHistory.Load(key));
            }
            finally { File.Delete(file); }
        }

        [Test]
        public void LegacyResultsRemainReadableButInvalidChoicesAndCountsAreRejected()
        {
            var key = Guid.NewGuid().ToString();
            var file = CompilerHistory.FileName(key);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                const string arm = "{\"Stats\":{\"Rank\":\"Good\",\"Slots\":2,\"BytesComplete\":true}}";
                string json = "{\"Version\":1,\"Entries\":[{\"Choice\":\"Target\",\"Fingerprint\":\"old\"," +
                    "\"Control\":" + arm + ",\"Candidate\":" + arm + "}]}";
                File.WriteAllText(file, json);
                var previous = CompilerHistory.Load(key).Single();
                Assert.That(previous.LegacyMetrics, Is.True);
                Assert.That(previous.Selected.Stats.Slots, Is.EqualTo(2));
                Assert.That(previous.Options, Has.Length.EqualTo(1));
                CompilerHistory.Save(key, previous);
                Assert.That(CompilerHistory.Load(key), Has.Count.EqualTo(2));
                foreach (string invalid in new[] { "{", json.Replace("Target", "Performance"),
                    json.Replace("\"Slots\":2", "\"Slots\":-1"), json.Replace("Good", "NotARank"),
                    json.Replace("\"Version\":1", "\"Version\":9") })
                {
                    File.WriteAllText(file, invalid);
                    Assert.Throws<InvalidDataException>(() => CompilerHistory.Load(key));
                }
            }
            finally { File.Delete(file); }
        }

        [Test]
        public void HistoryReopensFiveNewestRecordsAndRejectsIncompatibleData()
        {
            var key = Guid.NewGuid().ToString();
            var file = CompilerHistory.FileName(key);
            try
            {
                for (int i = 0; i < 7; i++)
                {
                    var arm = new CompilerArm { Stats = new CompilerSdkStats { Slots = i, Rank = "Good" } };
                    CompilerHistory.Save(key, new CompilerComparisonResult { Control = arm, Options = Array.Empty<CompilerArm>(), Fingerprint = "input" });
                }
                Assert.That(CompilerHistory.Load(key).Select(r => r.Selected.Stats.Slots), Is.EqualTo(new[] { 6, 5, 4, 3, 2 }));
                Assert.That(CompilerHistory.Load(key + "other"), Is.Empty);
                File.WriteAllText(file, "{}");
                Assert.Throws<InvalidDataException>(() => CompilerHistory.Load(key));
            }
            finally { File.Delete(file); }
        }
        [Test]
        public void ReopensAComparisonWithThreeDistinctMeasuredAlternatives()
        {
            var key = Guid.NewGuid().ToString();
            var file = CompilerHistory.FileName(key);
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file));
                string Arm(string id) => "{\"Layout\":\"" + id + "\",\"Stats\":{\"Slots\":3,\"Rank\":\"Good\"}}";
                File.WriteAllText(file, "{\"Version\":3,\"Entries\":[{\"SelectedIndex\":2,\"Fingerprint\":\"valid\",\"Control\":" + Arm("unchanged") +
                    ",\"Options\":[" + Arm("first") + "," + Arm("second") + "," + Arm("third") + "]}]}");
                Assert.That(CompilerHistory.Load(key).Single().Selected.Layout, Is.EqualTo("third"));
            }
            finally { File.Delete(file); }
        }

    }
}
