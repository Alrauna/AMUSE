using System.Collections.Generic;
using Alrauna.Amuse.Editor.Build;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Alrauna.Amuse.Tests.Editor.Build
{
    /// <summary>
    /// Pins the headless consent seam (H1). The seam is null in
    /// production, the recorder answers decline and records subjects,
    /// the gate consults the seam, and the fixture restores null before
    /// any fallible teardown step.
    /// Spec: docs/superpowers/specs/2026-10-19-liltoon-2-4-0-admission-and-headless-tests-design.md
    /// </summary>
    public sealed class ConsentSeamTests
    {
        private sealed class SeamProbeFixture : MergedConsumptionFixture
        {
            protected override string TempFolder =>
                "Assets/AmuseTests_SeamProbe";

            internal void AddProbeAuthoredEntry()
            {
                authored["probe"] = new AuthoredTriangle
                {
                    Key = "probe",
                    Expectation = TriangleExpectation.StaysTransparent,
                    SourceMainTexId = 0,
                    Remaining = 1,
                };
            }

            internal int AuthoredCount => authored.Count;

            internal Texture2D TrackProbeTexture()
            {
                return Track(new Texture2D(1, 1));
            }
        }

        [Test]
        public void Recorder_AnswersDeclineAndRecordsSubjects()
        {
            var recorder = new RecordingDeclineConsentPresenter();
            var subjects = new[] { "Shader 'Hidden/lilToonTransparent' is not a verified version" };

            var answer = recorder.Present(subjects);

            Assert.That(answer, Is.False, "the recorder always declines");
            Assert.That(recorder.SubjectsSeen, Is.EqualTo(subjects),
                "the recorder keeps every subject it was asked");
        }

        [Test]
        public void ArmedSeam_GateConsultsItAndDeclines()
        {
            var recorder = new RecordingDeclineConsentPresenter();
            AmusePlatformFinishPass.PresenterForTests = recorder.Present;
            try
            {
                var subjects = new[]
                {
                    "Shader 'Hidden/lilToonTransparent' is not a verified version",
                };

                var proceed = VersionConsentDialog.ShouldProceed(
                    subjects, batchMode: false,
                    presenter: AmusePlatformFinishPass.ResolveConsentPresenter(
                        consentPresenter: null));

                Assert.That(proceed, Is.False,
                    "the seam's decline answer must reach the gate");
                Assert.That(recorder.SubjectsSeen, Is.EqualTo(subjects),
                    "the gate must consult the seam, not only the recorder");
            }
            finally
            {
                AmusePlatformFinishPass.PresenterForTests = null;
            }
        }

        [Test]
        public void FixtureSetUpTearDown_LeavesTheSeamNull()
        {
            var fixture = new SeamProbeFixture();
            fixture.PinPerTextureAnisotropicFiltering();
            try
            {
                Assert.That(AmusePlatformFinishPass.PresenterForTests,
                    Is.Not.Null,
                    "set-up arms the seam for the merged-consumption suites");
            }
            finally
            {
                fixture.TearDown();
            }

            Assert.That(AmusePlatformFinishPass.PresenterForTests, Is.Null,
                "tear-down restores null before any fallible teardown step");
        }

        [Test]
        public void FixtureTearDownCleansUpBeforeItReportsAConsentSubject()
        {
            var fixture = new SeamProbeFixture();
            fixture.PinPerTextureAnisotropicFiltering();
            var probeTexture = fixture.TrackProbeTexture();
            try
            {
                fixture.AddProbeAuthoredEntry();
                AssetDatabase.CreateFolder("Assets", "AmuseTests_SeamProbe");
                RecordingDeclineConsentPresenter.SubjectLog.Add(
                    "probe subject");

                Assert.Throws<AssertionException>(
                    () => fixture.TearDown(),
                    "a recorded consent subject must fail the tear-down");

                Assert.That(fixture.AuthoredCount, Is.EqualTo(0),
                    "tear-down must clear the authored registry even when"
                    + " the consent assert throws");
                Assert.That(probeTexture == null, Is.True,
                    "tear-down must destroy tracked objects even when the"
                    + " consent assert throws");
                Assert.That(
                    AssetDatabase.IsValidFolder("Assets/AmuseTests_SeamProbe"),
                    Is.False,
                    "tear-down must delete the temp folder even when the"
                    + " consent assert throws");
                Assert.That(AmusePlatformFinishPass.PresenterForTests,
                    Is.Null,
                    "tear-down restores null before any fallible step");
            }
            finally
            {
                RecordingDeclineConsentPresenter.SubjectLog.Clear();
                if (AssetDatabase.IsValidFolder("Assets/AmuseTests_SeamProbe"))
                {
                    AssetDatabase.DeleteAsset("Assets/AmuseTests_SeamProbe");
                }
            }
        }
    }
}
