using System.Text.Json;
using LazyForza.App;
using LazyForza.Domain;
using LazyForza.Modules.LapAnalysis;
using LazyForza.Overlay;
using static LazyForza.Modules.LapAnalysis.TrackEnrollmentStep;

namespace LazyForza.IntegrationTests;

[TestClass]
[DoNotParallelize]
public sealed class EnrollmentNotificationTests
{
    [TestMethod]
    public void PendingStepsCoalesceAndSpeedWarningsRequireSustainedOverspeed()
    {
        var policy = new EnrollmentNoticePolicy();
        var prepared = new TrackEnrollmentProgress(TraceReady);
        var trace = new TrackEnrollmentProgress(FirstTrace);
        var now = trace.ChangedAt;
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(prepared, false, 0, now));
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, true, 0, now));
        Assert.AreEqual(EnrollmentOffer.Step, policy.Observe(trace, true, 12, now.AddSeconds(1)));
        policy.Consume(EnrollmentOffer.Step);
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, true, 30, now.AddSeconds(2)));
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, false, 30, now.AddSeconds(3)));
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, true, 30, now.AddSeconds(4)));
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, true, 30, now.AddSeconds(5)));
        Assert.AreEqual(EnrollmentOffer.Speed, policy.Observe(trace, true, 30, now.AddSeconds(6)));
        policy.Consume(EnrollmentOffer.Speed);
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, true, 5, now.AddSeconds(8)));
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, true, 50, now.AddSeconds(9)));
        Assert.AreEqual(EnrollmentOffer.None, policy.Observe(trace, true, 50, now.AddSeconds(20)));
        Assert.AreEqual(EnrollmentOffer.Step, policy.Observe(new(SecondTrace), true, 5, now.AddSeconds(21)));
        Assert.IsFalse(EnrollmentNoticePolicy.TooFast(PitLane, 30));
        Assert.IsTrue(EnrollmentNoticePolicy.TooFast(PitLane, 36));
        Assert.IsFalse(EnrollmentNoticePolicy.TooFast(Validation, 200));
    }

    [TestMethod]
    public void ObsoleteReceiptsDoNotReturnAfterAContextChange()
    {
        var saved = new TrackEnrollmentProgress(EstateSaved);
        var sprint = new TrackEnrollmentProgress(SprintSaved);
        var now = sprint.ChangedAt;
        Assert.AreSame(saved, EnrollmentNoticePolicy.Select(saved, null, now));
        Assert.IsNull(EnrollmentNoticePolicy.Select(saved, null, now.AddSeconds(10)));
        Assert.AreSame(sprint, EnrollmentNoticePolicy.Select(null, sprint, now.AddSeconds(20)));
        Assert.IsNull(EnrollmentNoticePolicy.Select(null, sprint, now.AddMinutes(1)));
    }

    [TestMethod]
    public void ExistingLayoutsRetainTheirPositionAndEachNotificationCanBeSwitchedOffSeparately()
    {
        var old = JsonSerializer.Deserialize<SeasonalFinishHudSettings>(
            """{"Enabled":true,"Left":194,"Scale":1.25,"ShowRaceSummary":true}""")!;
        Assert.IsTrue(old.ShowTrackEnrollment);
        var saved = old with { ShowTrackEnrollment = false };
        Assert.AreEqual(saved, SeasonalFinishHudSettings.Normalize(
            JsonSerializer.Deserialize<SeasonalFinishHudSettings>(JsonSerializer.Serialize(saved))));
        Assert.AreEqual(194, saved.Left);
        Assert.IsTrue(saved.Enabled && saved.ShowRaceSummary);
    }

    [TestMethod]
    [DataRow("zh-Hans")]
    [DataRow("en")]
    public void AllGuidanceFitsInTwoLinesAndHasNoUntranslatedPlaceholders(string language) => WpfTestHost.Run(() =>
    {
        AppLocalization.UseLanguage(language);
        var messages = Enum.GetValues<TrackEnrollmentStep>().Select(step => new TrackEnrollmentProgress(step, 2, 16))
            .Append(new(PitCorners)).Append(new(PitCorners, 8));
        var prompts = messages.Select(message => EnrollmentNoticeText.Create(message))
            .Append(EnrollmentNoticeText.Create(new(FirstTrace), true))
            .Append(EnrollmentNoticeText.Create(new(PitLane), true));
        var tooLong = new List<string>();
        foreach (var prompt in prompts)
        {
            var text = prompt.Category + prompt.Title + prompt.Instruction;
            Assert.IsFalse(text.Contains('{'), text);
            if (language == "en") Assert.IsFalse(text.Any(c => c is >= '\u3400' and <= '\u9fff'), text);
            if (SeasonalFinishSurface.EnrollmentInstruction(prompt.Instruction).Height > 38.1)
                tooLong.Add(prompt.Instruction);
        }
        Assert.IsEmpty(tooLong, string.Join(Environment.NewLine, tooLong));
    });
}
