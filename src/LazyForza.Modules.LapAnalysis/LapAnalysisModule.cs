using LazyForza.Analysis;
using LazyForza.Domain;
using LazyForza.Modules.Abstractions;
using LazyForza.Storage;

namespace LazyForza.Modules.LapAnalysis;

public sealed partial class LapAnalysisModule : LazyForzaModuleBase, IHudContribution
{
    public const string ModuleId = "lap-analysis";
    private const double AutomaticMatchMaximumTravelMeters = 1_200;
    private const double AutomaticMatchMinimumProgressMeters = 100;
    private const double AutomaticMatchMaximumProgressMeters = 220;
    private const double SharedStartMaximumTravelMeters = 1_800;
    private const int MaximumFineMatchCandidates = 12;
    private string AutomaticMatchRejectedStatus => RecordUnmatchedTracks ? "赛道未识别，正在记录。" : "赛道未识别。";
    private string AutomaticMatchRejectedInstruction => RecordUnmatchedTracks
        ? "完成一圈后可分析或收录路线。" : "可在圈速分析中开启“记录未匹配赛道”。";
    private const string AutomaticMatchRejectedTrackName = "未识别赛事";
    private static readonly TimeSpan AutomaticMatchMaximumDuration = TimeSpan.FromSeconds(30);
    private static readonly TimeSpan SharedStartMaximumDuration = TimeSpan.FromSeconds(60);
    private readonly LazyForzaStore store;
    private readonly Func<OverlayLayout> getOverlayLayout;
    private readonly Func<string?> playerCodeProvider;
    private readonly Action<DiagnosticSignal>? diagnosticSink;
    private readonly LapPersistenceWorker persistence;
    private readonly LapLifecycleStateMachine lifecycle = new();
    private readonly AutomaticTrackMatchStateMachine automaticMatch = new();
    private readonly List<TrackPoint> capture = [];
    private readonly List<LapSummary> visibleLaps = [];
    private readonly Dictionary<Guid, LapRecord> visibleLapDetails = [];
    private readonly List<CompatibleTrack> compatibleTracks = [];
    private int trackMetadataVersion;
    private readonly Dictionary<Guid, AutomaticMatchCandidate> automaticMatchCandidates = [];
    private readonly List<TrackMatchCandidateDiagnostic> automaticMatchCoarseEliminated = [];
    private int fineCandidateCursor;
    private AutomaticMatchCandidate[] fineSweepCandidates = [];
    private Fh6RawTelemetry? fineSweepSample;
    private bool fineSweepComplete;
    private readonly object lapGate = new();
    private ITelemetrySubscription? subscription;
    private CancellationTokenSource? runCancellation;
    private Task? runTask;
    private LapHudState? snapshot;
    private LapHudState? currentCompetitionSnapshot;
    private RecentCompetitionState? recentCompetition;
    private TrackMatchDiagnostics trackMatchDiagnostics = TrackMatchDiagnostics.Empty;
    private TrackTemplate? track;
    private TrackSpatialIndex? trackSpatialIndex;
    private IReadOnlyList<SectorDefinition> sectors = [];
    private bool captureArmed;
    private bool captureStartConfirmed;
    private bool captureEligibleForPointToPointFinish;
    private IReadOnlyList<SectorComparison>? heldComparisons;
    private DateTimeOffset holdComparisonsUntil;
    private double? heldCumulativeHistoricalDeltaSeconds;
    private DateTimeOffset heldCumulativeHistoricalDeltaUntil;
    private double? liveCumulativeHistoricalDeltaSeconds;
    private DateTimeOffset liveCumulativeHistoricalDeltaUntil;
    private int liveCumulativeHistoricalDeltaSector = -1;
    private readonly string? expectedTrackSource;
    private readonly string selectionSettingKey;
    private string? incompatibleTrackName;
    private bool trackMatchEverPlausible;
    private bool currentTrackGeometryPlausible = true;
    private bool forceTrackLearning;
    private volatile TrackEnrollmentProgress? manualEnrollment;
    public TrackEnrollmentProgress? ManualEnrollment => manualEnrollment;
    private DateTimeOffset? severeDeviationStartedAt;
    private double severeDeviationTravelMeters;
    private Vector3F? severeDeviationPreviousPosition;
    private DateTimeOffset? lastInferredCompetitionEndAt;
    private float lastInferredCompetitionRaceTime;

    // Transitional aliases keep the telemetry algorithm readable while state
    // ownership and transition rules live in LapLifecycleStateMachine.
    private List<LapSample> currentSamples => lifecycle.Samples;
    private ushort? previousLapNumber { get => lifecycle.PreviousLapNumber; set => lifecycle.PreviousLapNumber = value; }
    private float? previousCurrentLap { get => lifecycle.PreviousCurrentLap; set => lifecycle.PreviousCurrentLap = value; }
    private float? previousCurrentRaceTime { get => lifecycle.PreviousCurrentRaceTime; set => lifecycle.PreviousCurrentRaceTime = value; }
    private float? previousLastLap { get => lifecycle.PreviousLastLap; set => lifecycle.PreviousLastLap = value; }
    private float lastLapValueAtLapStart { get => lifecycle.LastLapValueAtLapStart; set => lifecycle.LastLapValueAtLapStart = value; }
    private float? lastRewindLapTime { get => lifecycle.LastRewindLapTime; set => lifecycle.LastRewindLapTime = value; }
    private TelemetryFrame? lastCompetitionFrame { get => lifecycle.LastCompetitionFrame; set => lifecycle.LastCompetitionFrame = value; }
    private DateTimeOffset lastCrossingAt { get => lifecycle.LastCrossingAt; set => lifecycle.LastCrossingAt = value; }
    private bool competitionActive { get => lifecycle.CompetitionActive; set => lifecycle.CompetitionActive = value; }
    private bool competitionSignalSuspended { get => lifecycle.CompetitionSignalSuspended; set => lifecycle.CompetitionSignalSuspended = value; }
    private bool lapArmed { get => lifecycle.LapArmed; set => lifecycle.LapArmed = value; }
    private bool waitingForInitialStartLine { get => lifecycle.WaitingForInitialStartLine; set => lifecycle.WaitingForInitialStartLine = value; }
    private int projectionIndex { get => lifecycle.ProjectionIndex; set => lifecycle.ProjectionIndex = value; }
    private int confidentProjectionCount { get => lifecycle.ConfidentProjectionCount; set => lifecycle.ConfidentProjectionCount = value; }
    private double lastS { get => lifecycle.LastS; set => lifecycle.LastS = value; }
    private double[] sectorStartTimes { get => lifecycle.SectorStartTimes; set => lifecycle.SectorStartTimes = value; }
    private double?[] completedSectorTimes { get => lifecycle.CompletedSectorTimes; set => lifecycle.CompletedSectorTimes = value; }
    private Guid sessionId { get => lifecycle.SessionId; set => lifecycle.SessionId = value; }
    private int validProjectionSamples { get => lifecycle.ValidProjectionSamples; set => lifecycle.ValidProjectionSamples = value; }
    private int invalidProjectionSamples => lifecycle.InvalidProjectionTimes.Count;
    private DateTimeOffset lapStartedAt { get => lifecycle.LapStartedAt; set => lifecycle.LapStartedAt = value; }
    private bool currentLapInvalidated { get => lifecycle.CurrentLapInvalidated; set => lifecycle.CurrentLapInvalidated = value; }
    private DateTimeOffset? nonCompetitionDrivingSince { get => lifecycle.NonCompetitionDrivingSince; set => lifecycle.NonCompetitionDrivingSince = value; }
    private int observedSectorIndex { get => lifecycle.ObservedSectorIndex; set => lifecycle.ObservedSectorIndex = value; }
    private List<TelemetryFrame> automaticMatchFrames => automaticMatch.Frames;
    private bool automaticMatchStarted { get => automaticMatch.Started; set => automaticMatch.Started = value; }
    private bool automaticMatchLocked { get => automaticMatch.Locked; set => automaticMatch.Locked = value; }
    private bool automaticMatchRejected { get => automaticMatch.Rejected; set => automaticMatch.Rejected = value; }
    private bool automaticMatchStartedMidLap { get => automaticMatch.StartedMidLap; set => automaticMatch.StartedMidLap = value; }
    private bool automaticMatchStartedAtConfirmedLine { get => automaticMatch.StartedAtConfirmedLine; set => automaticMatch.StartedAtConfirmedLine = value; }
    private bool automaticMatchRouteAcquired { get => automaticMatch.RouteAcquired; set => automaticMatch.RouteAcquired = value; }
    private bool automaticMatchHasSharedStart { get => automaticMatch.HasSharedStart; set => automaticMatch.HasSharedStart = value; }
    private double automaticMatchTravelMeters => automaticMatch.TravelMeters;
    private int automaticMatchCoarseEligibleCount { get => automaticMatch.CoarseEligibleCount; set => automaticMatch.CoarseEligibleCount = value; }

    public LapAnalysisModule(
        LazyForzaStore store,
        TelemetrySourceKind? expectedSource = null,
        Func<OverlayLayout>? getOverlayLayout = null,
        Action<DiagnosticSignal>? diagnosticSink = null,
        Func<string?>? playerCodeProvider = null)
        : base(new ModuleDescriptor(
            ModuleId,
            "圈速分析",
            "识别赛道、记录圈速，并对比分段与走线。",
            [],
            "lap-analysis",
            "lap-settings",
            true))
    {
        this.store = store;
        trackMetadataVersion = store.TrackMetadataVersion;
        LoadDeltaOptions();
        recordUnmatchedTracks = bool.TryParse(store.GetAppSetting(RecordUnmatchedTracksSettingKey), out var recordUnmatched) && recordUnmatched;
        this.getOverlayLayout = getOverlayLayout ?? (() => new OverlayLayout());
        this.diagnosticSink = diagnosticSink;
        this.playerCodeProvider = playerCodeProvider ?? (() => null);
        persistence = new LapPersistenceWorker(
            store,
            LogIfInitialized,
            exception => RecordDiagnostic(
                "lap.persistence-failed",
                $"圈速写入失败：{exception.Message}",
                true,
                DateTimeOffset.UtcNow),
            () => Interlocked.Increment(ref recordedRoutesVersion));
        expectedTrackSource = expectedSource is null ? null : TelemetryDataPartition.TrackSource(expectedSource.Value);
        RecoverUnmatchedCaptures();
        ReconcileRecordedRoutes();
        selectionSettingKey = TrackWorld.Key($"lap.selectedTrack.{expectedTrackSource ?? "all"}", store.DrivingWorldId);
        foreach (var candidateId in store.DrivingTracks(expectedTrackSource).Select(candidate => candidate.Id))
        {
            if (store.LoadTrack(candidateId) is not { } saved || !IsCompatible(saved.Track, saved.Sectors)) continue;
            compatibleTracks.Add(new CompatibleTrack(saved.Track, saved.Sectors));
        }
        store.SetAppSetting(selectionSettingKey, string.Empty);
        if (compatibleTracks.Count == 0)
        {
            var latestGameEventTrack = store.DrivingTracks(expectedTrackSource)
                .Where(summary => summary.TimingKind == TrackTimingKind.GameEvent && !summary.IsRecordOnly)
                .Select(summary => store.LoadTrack(summary.Id))
                .Where(saved => saved is not null)
                .Select(saved => saved!.Value)
                .OrderByDescending(saved => saved.Track.UpdatedAt)
                .FirstOrDefault();
            if (latestGameEventTrack.Track is not null)
                incompatibleTrackName = latestGameEventTrack.Track.Name;
        }
        trackMatchDiagnostics = new TrackMatchDiagnostics(
            DateTimeOffset.MinValue,
            "等待比赛或起点",
            compatibleTracks.Count,
            0,
            0,
            [],
            []);
    }

    public string Id => "hud.lap-sectors";
    public HudContributionKind Kind => HudContributionKind.LapSectors;
    public int ZIndex => 20;
    public object? Snapshot => Volatile.Read(ref snapshot);
    public TrackMatchDiagnostics MatchDiagnostics => Volatile.Read(ref trackMatchDiagnostics);
    public LapHudState? CurrentCompetitionSnapshot => competitionActive
        ? Volatile.Read(ref currentCompetitionSnapshot)
        : null;
    public LapHudState? CompetitionPageSnapshot => competitionActive
        ? Volatile.Read(ref currentCompetitionSnapshot)
        : GetRecentCompetition()?.Snapshot;
    public TrackTemplate? CurrentTrack => track;
    public IReadOnlyList<TrackCorrectionCandidate> CorrectionCandidates
    {
        get
        {
            var diagnostics = MatchDiagnostics;
            var suggested = diagnostics.TopCandidates
                .Select((candidate, index) => (candidate, rank: index + 1))
                .ToDictionary(item => item.candidate.TrackId, item => item);
            CompatibleTrack[] available;
            lock (recordedRouteManagementGate) available = compatibleTracks.ToArray();
            return available
                .Select(candidate =>
                {
                    suggested.TryGetValue(candidate.Track.Id, out var match);
                    var evidence = match.candidate is null
                        ? "未进入当前前三候选，可按官方赛事名称人工核对。"
                        : $"候选 {match.rank} · 平均偏差 " +
                          $"{(match.candidate.MeanDistanceMeters is double mean ? $"{mean:0.0} m" : "—")} · " +
                          $"路线进度 {match.candidate.ProgressMeters:0} m · 有效率 {match.candidate.ValidRatio:P0}";
                    return new TrackCorrectionCandidate(
                        candidate.Track.Id,
                        candidate.Track.Name,
                        candidate.Track.LayoutKind,
                        candidate.Track.Category,
                        candidate.Track.LengthMeters,
                        track?.Id == candidate.Track.Id,
                        match.candidate is null ? null : match.rank,
                        evidence);
                })
                .OrderBy(candidate => candidate.SuggestedRank ?? int.MaxValue)
                .ThenBy(candidate => candidate.TrackName, StringComparer.CurrentCulture)
                .ToArray();
        }
    }
    public IReadOnlyList<LapSummary> VisibleLaps
    {
        get { lock (lapGate) return visibleLaps.ToArray(); }
    }
    public IReadOnlyList<LapSummary> CurrentSessionLaps
    {
        get
        {
            lock (lapGate)
            {
                return visibleLaps.Where(lap => lap.SessionId == sessionId).OrderBy(lap => lap.StartedAt).ToArray();
            }
        }
    }
    public IReadOnlyList<LapRecord> LoadLapDetails(IReadOnlyCollection<Guid> lapIds)
    {
        if (lapIds.Count == 0) return [];
        var requestedIds = lapIds.Distinct().ToArray();
        Dictionary<Guid, LapRecord> cached;
        lock (lapGate)
        {
            cached = requestedIds
                .Where(visibleLapDetails.ContainsKey)
                .ToDictionary(id => id, id => visibleLapDetails[id]);
        }

        var missingIds = requestedIds.Where(id => !cached.ContainsKey(id)).ToArray();
        foreach (var lap in store.LoadLapsByIds(missingIds)) cached[lap.Id] = lap;
        lock (lapGate)
        {
            foreach (var lap in cached.Values) visibleLapDetails[lap.Id] = lap;
            TrimVisibleLapDetails();
        }

        return requestedIds
            .Where(cached.ContainsKey)
            .Select(id => cached[id])
            .ToArray();
    }
    public Guid CurrentSessionId => sessionId;
    public int? CurrentCompetitionPerformanceClass
    {
        get
        {
            if (lastCompetitionFrame is { } frame)
                return PerformanceClassCatalog.Resolve(frame.Raw.CarClass, frame.Raw.CarPerformanceIndex);
            lock (lapGate)
                return visibleLaps.LastOrDefault(lap => lap.SessionId == sessionId)?.Vehicle.CarClass;
        }
    }
    public int? CurrentCompetitionPerformanceIndex
    {
        get
        {
            if (lastCompetitionFrame is { } frame && frame.Raw.CarPerformanceIndex > 0)
                return frame.Raw.CarPerformanceIndex;
            lock (lapGate)
                return visibleLaps.LastOrDefault(lap => lap.SessionId == sessionId)?.Vehicle.PerformanceIndex;
        }
    }
    public bool IsCompetitionActive => competitionActive && !competitionSignalSuspended;
    public bool HasCurrentCompetitionSession => competitionActive;
    public bool HasCompetitionPageContent => competitionActive || GetRecentCompetition() is not null;
    public bool IsShowingRecentCompetition => !competitionActive && GetRecentCompetition() is not null;
    public bool IsTrackLearningRequested => forceTrackLearning;
    public DateTimeOffset? RecentCompetitionExpiresAt => GetRecentCompetition()?.ExpiresAt;
    public static TimeSpan RecentCompetitionRetention { get; } = TimeSpan.FromMinutes(5);
    public string? IncompatibleTrackName => incompatibleTrackName;

    protected override async ValueTask OnStartAsync(CancellationToken cancellationToken)
    {
        runCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        subscription = await Context.Telemetry.SubscribeAsync(ModuleId, runCancellation.Token).ConfigureAwait(false);
        await Context.Hud.AttachAsync(this, cancellationToken).ConfigureAwait(false);
        persistence.Start();
        PublishWaitingForCompetition();
        runTask = Task.Run(() => ConsumeAsync(subscription.Frames, runCancellation.Token), CancellationToken.None);
    }

    protected override async ValueTask OnStopAsync(CancellationToken cancellationToken)
    {
        runCancellation?.Cancel();
        if (subscription is not null) await subscription.DisposeAsync().ConfigureAwait(false);
        if (runTask is not null)
        {
            try { await runTask.ConfigureAwait(false); } catch (OperationCanceledException) { }
        }

        FinishUnmatchedCapture(false);
        await persistence.StopAsync().ConfigureAwait(false);

        await Context.Hud.DetachAsync(Id, cancellationToken).ConfigureAwait(false);
        subscription = null;
        runTask = null;
        runCancellation?.Dispose();
        runCancellation = null;
        ResetCompetitionSession();
        competitionActive = false;
        ClearRecentCompetition();
        Volatile.Write(ref snapshot, null);
    }

    private async Task ConsumeAsync(System.Threading.Channels.ChannelReader<TelemetryFrame> frames, CancellationToken cancellationToken)
    {
        await foreach (var frame in frames.ReadAllAsync(cancellationToken).ConfigureAwait(false))
        {
            Observe(frame);
        }
    }

    public void Observe(TelemetryFrame frame)
    {
        lock (recordedRouteManagementGate)
        {
            if (managingRecordedRoutes) return;
            ObserveFrame(frame);
        }
    }

    private void ObserveFrame(TelemetryFrame frame)
    {
        RefreshTrackMetadata();
        ApplyEnrolledTrack();
        var raw = frame.Raw;
        if (!TelemetryContextClassifier.IsCompetition(raw))
        {
            ObserveBetweenRaces(frame);
            if (competitionActive && TelemetryContextClassifier.IsDriving(raw))
            {
                nonCompetitionDrivingSince ??= frame.ArrivalTime;
                competitionSignalSuspended = true;
                if (frame.ArrivalTime - nonCompetitionDrivingSince >= TimeSpan.FromSeconds(2))
                {
                    var learnedRoute = TryCompletePendingRouteLearningAtCompetitionEnd();
                    var recoveredFinalLap = learnedRoute ? null : TryCompletePendingLapAtCompetitionEnd();
                    if (!learnedRoute &&
                        recoveredFinalLap is null &&
                        lapArmed &&
                        currentSamples.Count >= 20)
                    {
                        RecordDiagnostic(
                            "lap.not-settled-on-exit",
                            "比赛会话结束时仍有一圈未能结算。",
                            true,
                            frame.ArrivalTime,
                            new Dictionary<string, string>
                            {
                                ["samples"] = currentSamples.Count.ToString(),
                                ["validProjectionSamples"] = validProjectionSamples.ToString(),
                                ["invalidProjectionSamples"] = invalidProjectionSamples.ToString(),
                                ["lastProgressMeters"] = lastS.ToString("0.0")
                            });
                    }
                    RecordDiagnostic(
                        "race.inferred-end",
                        recoveredFinalLap is null
                            ? "持续收到非比赛驾驶帧，程序据此结束当前比赛会话。"
                            : "持续收到非比赛驾驶帧，程序在结束会话前补记了最后一圈。",
                        false,
                        frame.ArrivalTime,
                        new Dictionary<string, string>
                        {
                            ["sessionId"] = sessionId.ToString(),
                            ["lapNumber"] = raw.LapNumber.ToString(),
                            ["currentLap"] = raw.CurrentLap.ToString("0.000"),
                            ["lastLap"] = raw.LastLap.ToString("0.000"),
                            ["recoveredFinalLap"] = (recoveredFinalLap is not null).ToString()
                        });
                    lastInferredCompetitionEndAt = frame.ArrivalTime;
                    lastInferredCompetitionRaceTime =
                        lastCompetitionFrame?.Raw.CurrentRaceTime ?? raw.CurrentRaceTime;
                    LogIfInitialized(learnedRoute
                        ? $"Sustained non-competition driving ended session {sessionId}; learned a route from the confirmed event exit."
                        : recoveredFinalLap is null
                            ? $"Sustained non-competition driving ended session {sessionId}."
                            : $"Sustained non-competition driving ended session {sessionId}; recovered final lap {recoveredFinalLap.Id} without a timer reset.");
                    if (forceTrackLearning && !learnedRoute)
                        manualEnrollment = new(TrackEnrollmentStep.Incomplete);
                    PublishCompetitionEnd(frame, recoveredFinalLap, nextCompetition: false);
                    EndCompetitionSession();
                }
                PublishWaitingForCompetition(frame);
                return;
            }

            nonCompetitionDrivingSince = null;
            if (competitionActive && !competitionSignalSuspended)
            {
                competitionSignalSuspended = true;
                LogIfInitialized(
                    $"Competition signal suspended; preserving session {sessionId} and the current lap. " +
                    $"lap={raw.LapNumber}, current={raw.CurrentLap:0.000}, last={raw.LastLap:0.000}, race={raw.CurrentRaceTime:0.000}, " +
                    $"capturePoints={capture.Count}, pointToPointEligible={captureEligibleForPointToPointFinish}.");
            }
            PublishWaitingForCompetition(frame);
            return;
        }

        nonCompetitionDrivingSince = null;

        if (competitionActive)
        {
            if (ShouldBeginNewCompetitionSession(frame))
            {
                var recoveredFinalLap = TryCompletePendingLapAtCompetitionEnd();
                LogIfInitialized(recoveredFinalLap is null
                    ? $"Detected a new competition from the reset clock and finish/new-grid evidence; closing session {sessionId}."
                    : $"Detected a new competition from the reset clock and finish/new-grid evidence; recovered final lap {recoveredFinalLap.Id} before closing session {sessionId}.");
                PublishCompetitionEnd(frame, recoveredFinalLap, nextCompetition: true);
                ResetCompetitionSession();
                competitionActive = false;
            }
            else if (competitionSignalSuspended)
            {
                competitionSignalSuspended = false;
                ClearBetweenRaces();
                LogIfInitialized($"Competition signal resumed; continuing session {sessionId}.");
            }
        }

        if (!competitionActive)
        {
            BeginCompetitionSession(frame);
        }
        lastCompetitionFrame = frame;

        var lapNumberAdvanced = previousLapNumber is ushort previousNumber && raw.LapNumber > previousNumber;
        var lapNumberWentBack = previousLapNumber is ushort previousNumberForRewind && raw.LapNumber < previousNumberForRewind;
        var lapTimerWentBack = previousCurrentLap is float previousLapTime && raw.CurrentLap < previousLapTime - 0.2f;
        var raceTimerWentBack = previousCurrentRaceTime is float previousRaceTime &&
            raw.CurrentRaceTime < previousRaceTime - 0.2f;
        var shortGridReset = waitingForInitialStartLine && raw.CurrentRaceTime <= 5 &&
            raw.CurrentRaceTime > previousCurrentRaceTime && raw.CurrentLap is >= 0 and <= .05f &&
            previousCurrentLap > raw.CurrentLap + .01f;
        var sameLapTimerReset = !lapNumberAdvanced && (lapTimerWentBack || shortGridReset) && !raceTimerWentBack &&
            previousLapNumber == raw.LapNumber;
        var timerResetAtStartLine = sameLapTimerReset &&
            (waitingForInitialStartLine ||
             previousCurrentLap is >= 5 && raw.CurrentLap <= 2 && IsStartLineGeometryPlausible(raw.Position));
        var crossingSignal = lapNumberAdvanced || timerResetAtStartLine;
        var lastLapUpdated = raw.LastLap > 0 && Math.Abs(raw.LastLap - lastLapValueAtLapStart) > 0.0005f;
        var pointToPointFinishReset = track?.LayoutKind == TrackLayoutKind.PointToPoint && lapNumberAdvanced;
        var officialResultChanged = lastLapUpdated && raw.LastLap != previousLastLap;
        var finalLapSignal = !lapNumberWentBack && !raceTimerWentBack &&
                             (!lapTimerWentBack || pointToPointFinishReset) &&
                             officialResultChanged &&
                             (track?.LayoutKind == TrackLayoutKind.PointToPoint || !crossingSignal) &&
                             IsPendingRouteCompleteAtFinish(raw.Position, raw.CurrentLap, true, raw.LastLap);
        var startsFollowingLap = lifecycle.AwaitingCircuitClockReset && !lapNumberWentBack && !raceTimerWentBack &&
                                 lapTimerWentBack && raw.CurrentLap <= 2;
        var crossed = startsFollowingLap ||
                      (crossingSignal || finalLapSignal) && frame.ArrivalTime - lastCrossingAt >= TimeSpan.FromSeconds(2);
        var initialStartCrossing = startsFollowingLap || crossed && crossingSignal && !finalLapSignal && waitingForInitialStartLine;
        if (lapNumberWentBack || raceTimerWentBack) lifecycle.AwaitingCircuitClockReset = false;
        ObserveDelayedLapResult(frame, officialResultChanged, lapNumberWentBack || raceTimerWentBack);
        if (crossed)
        {
            lastCrossingAt = frame.ArrivalTime;
            LogIfInitialized(
                $"Lap crossing detected ({(finalLapSignal ? "last-lap update" : "timer/lap-number")}): lap={raw.LapNumber}, current={raw.CurrentLap:0.000}, last={raw.LastLap:0.000}, race={raw.CurrentRaceTime:0.000}, samples={currentSamples.Count}.");
        }
        var rewound = lapNumberWentBack || !crossed && lapTimerWentBack;
        if (rewound || raceTimerWentBack || startsFollowingLap) finishedTrackEvidence = null;
        if (rewound || raceTimerWentBack) lastCircuitCrossing = null;
        if (rewound)
            LogIfInitialized(
                $"Rewind detected: lap={raw.LapNumber}, current={raw.CurrentLap:0.000}; preserving session {sessionId}.");
        if (crossed) waitingForInitialStartLine = false;

        if (!forceTrackLearning && !automaticMatchLocked)
        {
            if (rewound && RestoreMatchBeforeRewind(frame, lapNumberWentBack)) rewound = false;
            if (compatibleTracks.Count > 0) ObserveAutomaticTrackMatch(frame, crossed && crossingSignal && !finalLapSignal);
            if (automaticMatchLocked) DiscardUnmatchedCapture();
            else ObserveUnmatchedCapture(frame, crossed, rewound, lastLapUpdated && previousLastLap != raw.LastLap);
            UpdatePrevious(raw);
            return;
        }

        if (track is null)
        {
            if (rewound)
            {
                capture.Clear();
                if (forceTrackLearning && manualEnrollment?.Step != TrackEnrollmentStep.Rewound)
                    manualEnrollment = new(TrackEnrollmentStep.Rewound);
                captureArmed = false;
                captureStartConfirmed = false;
                captureEligibleForPointToPointFinish = false;
                PublishLearning(frame, TrackLearningPhase.WaitingForStartLine,
                    "检测到倒转，已取消本次学习。",
                    "重新通过起点，再完整跑完一条环道或定点赛道。", 0);
                UpdatePrevious(raw);
                return;
            }

            if (!captureArmed)
            {
                if (forceTrackLearning && manualEnrollment?.Step != TrackEnrollmentStep.Rewound)
                    manualEnrollment = new(TrackEnrollmentStep.Learning);
                capture.Clear();
                captureArmed = true;
                captureStartConfirmed = crossed;
                if (crossed) captureEligibleForPointToPointFinish = true;
                AddCapturePoint(raw.Position);
                PublishLearning(frame, TrackLearningPhase.WaitingForStartLine,
                    "已进入比赛，等待起点。",
                    "起点确认后开始学习。", 0);
            }
            else
            {
                AddCapturePoint(raw.Position);
                var inferredLayout = capture.Count >= 40
                    ? TrackAlgorithms.InferLayout(capture)
                    : TrackLayoutKind.Circuit;
                var hasCompletedTime = raw.LastLap >= 10 || raw.CurrentLap >= 10 || previousCurrentLap is >= 10;
                var pointToPointFinished = capture.Count >= 40 &&
                                           inferredLayout == TrackLayoutKind.PointToPoint &&
                                           captureEligibleForPointToPointFinish &&
                                           hasCompletedTime &&
                                           (lastLapUpdated || lapNumberAdvanced);

                if (pointToPointFinished)
                {
                    CompleteTemplate(frame.Source, TrackLayoutKind.PointToPoint);
                    lapArmed = false;
                }
                else if (crossed && !captureStartConfirmed)
                {
                    if (forceTrackLearning && manualEnrollment?.Step == TrackEnrollmentStep.Rewound)
                        manualEnrollment = new(TrackEnrollmentStep.Restarted);
                    capture.Clear();
                    captureStartConfirmed = true;
                    captureEligibleForPointToPointFinish = true;
                    lastLapValueAtLapStart = raw.LastLap;
                    AddCapturePoint(raw.Position);
                    PublishLearning(frame, TrackLearningPhase.CapturingReferenceLap,
                        "正在学习参考路线。",
                        "完整跑完路线，期间不要倒带、传送或退出。", 0);
                }
                else if (crossed && captureStartConfirmed && capture.Count >= 40)
                {
                    var layout = TrackAlgorithms.InferLayout(capture);
                    if (CompleteTemplate(frame.Source, layout) && layout == TrackLayoutKind.Circuit)
                    {
                        BeginLap(raw.CurrentLap, raw.LastLap, frame.ArrivalTime);
                        lapArmed = true;
                    }
                    else
                    {
                        lapArmed = false;
                    }
                }
                else if (crossed)
                {
                    if (forceTrackLearning) manualEnrollment = new(TrackEnrollmentStep.Restarted);
                    capture.Clear();
                    captureStartConfirmed = true;
                    captureEligibleForPointToPointFinish = true;
                    lastLapValueAtLapStart = raw.LastLap;
                    AddCapturePoint(raw.Position);
                    PublishLearning(frame, TrackLearningPhase.CapturingReferenceLap,
                        "轨迹不足，已从本次起点重新开始。",
                        "完整跑完路线即可保存。", 0);
                }
                else
                {
                    var referenceSeconds = raw.BestLap > 10 ? raw.BestLap : raw.LastLap > 10 ? raw.LastLap : 90;
                    PublishLearning(frame,
                        captureStartConfirmed ? TrackLearningPhase.CapturingReferenceLap : TrackLearningPhase.WaitingForStartLine,
                        captureStartConfirmed
                            ? $"正在学习 · {raw.CurrentLap:0.0} 秒 · {capture.Count} 个轨迹点"
                            : $"正在确认起点 · {capture.Count} 个轨迹点",
                        captureStartConfirmed
                            ? "完整跑完路线。"
                            : "起点确认后重新采集。",
                        captureStartConfirmed ? Math.Clamp(raw.CurrentLap / referenceSeconds, 0.02, 0.95) : 0);
                }
            }

            UpdatePrevious(raw);
            return;
        }

        UpdateTrackMatchPlausibility(raw.Position);

        if (waitingForInitialStartLine && !crossed &&
            !(track.LayoutKind == TrackLayoutKind.PointToPoint && lapArmed))
        {
            PublishAwaitingStartLine(frame);
            UpdatePrevious(raw);
            return;
        }

        if (rewound)
        {
            RecoverFromRewind(frame);
        }

        if (crossed)
        {
            if (initialStartCrossing)
            {
                BeginLap(raw.CurrentLap, raw.LastLap, frame.ArrivalTime);
                lapArmed = true;
            }
            else
            {
                LapRecord? completedLap = null;
                var historicalReference = EnsureDeltaReference(frame);
                if (lapArmed && currentSamples.Count >= 20) completedLap = CompleteLap(frame);
                if (completedLap is null && lapArmed)
                {
                    RecordDiagnostic(
                        "lap.not-settled",
                        "检测到过线或完赛信号，但当前圈未能结算。",
                        true,
                        frame.ArrivalTime,
                        new Dictionary<string, string>
                        {
                            ["samples"] = currentSamples.Count.ToString(),
                            ["validProjectionSamples"] = validProjectionSamples.ToString(),
                            ["invalidProjectionSamples"] = invalidProjectionSamples.ToString(),
                            ["currentLap"] = raw.CurrentLap.ToString("0.000"),
                            ["lastLap"] = raw.LastLap.ToString("0.000")
                        });
                }
                if (completedLap is not null)
                {
                    RememberFinishCrossing(frame, completedLap, finalLapSignal);
                    lifecycle.AwaitingOfficialResult = !lastLapUpdated && track.LayoutKind == TrackLayoutKind.Circuit
                        ? completedLap : null;
                    heldComparisons = BuildCompletedComparisons(completedLap);
                    heldCumulativeHistoricalDeltaSeconds = CompletedLapDelta(completedLap, historicalReference);
                    heldCumulativeHistoricalDeltaUntil = heldCumulativeHistoricalDeltaSeconds is null
                        ? DateTimeOffset.MinValue
                        : frame.ArrivalTime + LapHudDisplayTiming.CumulativeHistoricalDeltaDuration;
                    holdComparisonsUntil = frame.ArrivalTime + CompletedLapHoldDuration();
                }
                lifecycle.AwaitingCircuitClockReset = track.LayoutKind == TrackLayoutKind.Circuit &&
                    raw.CurrentLap >= 5 && !lapTimerWentBack && (finalLapSignal || lapNumberAdvanced);
                if (finalLapSignal || lifecycle.AwaitingCircuitClockReset)
                {
                    lapArmed = false;
                }
                else
                {
                    BeginLap(raw.CurrentLap, raw.LastLap, frame.ArrivalTime);
                    lapArmed = true;
                }
            }
        }

        ObserveRecordedRouteCapture(frame, rewound, crossed);

        var projection = TrackAlgorithms.ProjectConstrained(
            track.Points,
            raw.Position.X,
            raw.Position.Y,
            raw.Position.Z,
            projectionIndex);
        var validProjection = IsProjectionValid(track, projection);
        if (!validProjection)
        {
            // A dropped packet, rewind, or a sparse route can move farther than the
            // constrained projection window. Reacquire globally before treating the
            // route itself as wrong.
            var reacquired = TrackAlgorithms.ProjectRange(
                track.Points,
                raw.Position.X,
                raw.Position.Y,
                raw.Position.Z,
                0,
                track.Points.Count - 2);
            if (IsProjectionValid(track, reacquired))
            {
                projection = reacquired;
                validProjection = true;
            }
        }

        if (!rewound &&
            automaticMatchLocked && track.Id != recordedSessionTrackId &&
            !validProjection &&
            ObserveSevereDeviation(frame))
        {
            RestartAutomaticTrackMatchAfterSevereDeviation(frame);
            UpdatePrevious(raw);
            return;
        }

        if (validProjection || rewound) ResetSevereDeviationEvidence();
        if (validProjection && lapArmed)
        {
            projectionIndex = projection.SegmentIndex;
            confidentProjectionCount++;
            lastS = projection.S;
            validProjectionSamples++;
            trackMatchEverPlausible = true;
            currentTrackGeometryPlausible = true;
        }
        else
        {
            confidentProjectionCount = Math.Max(0, confidentProjectionCount - 3);
            if (lapArmed) lifecycle.InvalidProjectionTimes.Add(raw.CurrentLap);
        }

        var matchState = confidentProjectionCount >= 30 ? TrackMatchState.Confirmed : confidentProjectionCount > 5 ? TrackMatchState.Candidate : TrackMatchState.Unknown;
        if (validProjection && lapArmed)
        {
            currentSamples.Add(new LapSample(
                projection.S, raw.CurrentLap, raw.Speed, raw.CurrentEngineRpm, raw.Gear,
                frame.Normalized.AccelRatio, frame.Normalized.BrakeRatio, 0,
                raw.Position.X, raw.Position.Y, raw.Position.Z,
                CaptureDynamics(raw)));
        }

        var currentSector = sectors.Count == 0 ? 0 : Math.Clamp(sectors.ToList().FindLastIndex(sector => lastS >= sector.StartS), 0, sectors.Count - 1);
        UpdateSectorProgress(currentSector, raw.CurrentLap, rewound);
        PublishComparison(frame, matchState, currentSector, validProjection && lapArmed);
        UpdatePrevious(raw);
    }

    private void ObserveAutomaticTrackMatch(TelemetryFrame frame, bool confirmedStartCrossing)
    {
        var raw = frame.Raw;
        UpdateAutomaticMatchGeometryPlausibility(raw.Position);

        if (confirmedStartCrossing)
        {
            StartAutomaticTrackMatch(
                frame,
                allowMidRouteStart: false,
                startedAtConfirmedLine: true,
                reason: "confirmed-start/all-layouts");
        }
        else if (!automaticMatchStarted &&
                 !automaticMatchRejected &&
                 CanStartAutomaticTrackIdentification(raw.Position))
        {
            StartAutomaticTrackMatch(
                frame,
                allowMidRouteStart: false,
                startedAtConfirmedLine: false,
                reason: "event-start/all-layouts");
        }

        if (automaticMatchRejected)
        {
            PublishAutomaticMatchRejected(frame);
            return;
        }

        if (!automaticMatchStarted)
        {
            PublishAwaitingStartLine(frame);
            return;
        }

        ObserveMatchGeometry(frame);

        var ranked = automaticMatchCandidates.Values
            .Where(candidate => !candidate.IsEliminated &&
                                candidate.ValidObservations >= 4)
            .OrderBy(candidate => candidate.HasLostRoute)
            .ThenBy(candidate => candidate.Quality)
            .ThenByDescending(candidate => candidate.ProgressMeters)
            .ToArray();
        var best = ranked.FirstOrDefault();
        var second = ranked.Length > 1 ? ranked[1] : null;
        if (!automaticMatchHasSharedStart && best is not null && ranked.Skip(1).Any(best.SharesStartWith))
            automaticMatchHasSharedStart = true;

        if (fineSweepComplete && best is not null && IsAutomaticMatchConfident(best, ranked))
        {
            if (!ReferenceEquals(automaticMatchFrames[^1], frame)) automaticMatchFrames.Add(frame);
            LockAutomaticTrackMatch(best, second, frame.ArrivalTime);
            if (waitingForInitialStartLine)
            {
                PublishAwaitingStartLine(frame);
            }
            else
            {
                PublishComparison(
                    frame,
                    confidentProjectionCount >= 30 ? TrackMatchState.Confirmed : TrackMatchState.Candidate,
                    CurrentSectorIndex(),
                    validProjectionSamples > 0);
            }
            return;
        }

        var elapsed = TimeSpan.FromSeconds(automaticMatch.MovingSeconds);
        var travelLimit = AutomaticMatchTravelLimitMeters();
        // A shared road can be longer than the search budget. Keep observing while there
        // is route evidence, even when the identifying junction is late in the lap.
        var awaitingRouteEvidence = best is { HasLostRoute: false } &&
                                    (automaticMatchHasSharedStart || automaticMatchTravelMeters < best.RequiredProgressMeters);
        if (fineSweepComplete && !awaitingRouteEvidence && (automaticMatchTravelMeters >= travelLimit ||
            elapsed >= (automaticMatchHasSharedStart ? SharedStartMaximumDuration : AutomaticMatchMaximumDuration)))
        {
            automaticMatchRejected = true;
            automaticMatchStarted = false;
            currentTrackGeometryPlausible = false;
            var evidence = ranked.Take(3)
                .Select(candidate =>
                    $"{candidate.Saved.Track.Name}: valid={candidate.ValidRatio:P0}, mean={candidate.MeanDistanceMeters:0.0}m, progress={candidate.ProgressMeters:0}m")
                .ToArray();
            LogIfInitialized(
                $"Automatic track identification rejected after {automaticMatchTravelMeters:0}m/{elapsed.TotalSeconds:0.0}s " +
                $"(limit={travelLimit:0}m). " +
                (evidence.Length == 0 ? "No start-compatible candidates." : string.Join("; ", evidence)));
            PublishAutomaticMatchRejected(frame);
            PublishTrackMatchDiagnostics(frame.ArrivalTime, "未找到可靠匹配", ranked);
            return;
        }

        PublishAutomaticMatching(frame, best, second);
        PublishTrackMatchDiagnostics(frame.ArrivalTime, "精匹配中", ranked);
    }

    private void ObserveMatchGeometry(TelemetryFrame frame)
    {
        var moved = automaticMatch.LastPosition != frame.Raw.Position;
        if (moved)
        {
            foreach (var candidate in automaticMatchCandidates.Values)
                candidate.ObserveCoarse(frame.Raw.Position);
        }
        if (moved || fineCandidateCursor > 0)
        {
            if (fineCandidateCursor == 0) fineSweepSample = frame.Raw;
            SelectFineMatchCandidates();
            foreach (var candidate in automaticMatchCandidates.Values.Where(candidate => candidate.IsFineCandidate))
                candidate.ObserveProjection(fineSweepSample!);
        }
        if (!automaticMatchRouteAcquired && automaticMatchCandidates.Values.Any(candidate => candidate.RouteAcquired))
        {
            automaticMatchRouteAcquired = true;
            automaticMatch.ClearObservation();
        }
        automaticMatch.Observe(frame);
    }

    private bool RestoreMatchBeforeRewind(TelemetryFrame frame, bool crossedBack)
    {
        if (!automaticMatchStarted) return false;
        var confirmed = automaticMatchStartedAtConfirmedLine;
        var acquired = automaticMatchRouteAcquired;
        var retained = automaticMatchFrames.TakeWhile(sample => !crossedBack &&
            sample.Raw.LapNumber == frame.Raw.LapNumber && sample.Raw.CurrentLap < frame.Raw.CurrentLap &&
            sample.Raw.CurrentRaceTime < frame.Raw.CurrentRaceTime).ToArray();
        if (retained.Length == 0)
        {
            if (!crossedBack && confirmed && automaticMatchFrames.FirstOrDefault() is { } start &&
                start.Raw.LapNumber == frame.Raw.LapNumber && frame.Raw.CurrentLap <= .1f &&
                Math.Abs(start.Raw.CurrentRaceTime - frame.Raw.CurrentRaceTime) <= .1f &&
                DistanceMeters(start.Raw.Position, frame.Raw.Position) <= 5)
            {
                StartAutomaticTrackMatch(frame, false, true, "rewind-to-start");
                DiscardUnmatchedCapture();
                if (RecordUnmatchedTracks)
                    unmatchedCapture = new(frame, sessionId, PlayerIdentitySettings.Normalize(playerCodeProvider()), true, worldId: store.DrivingWorldId);
                return true;
            }
            ResetAutomaticMatchState();
            return false;
        }

        StartAutomaticTrackMatch(retained[0], automaticMatchStartedMidLap, confirmed, "rewind");
        if (acquired)
        {
            DiscardUnmatchedCapture();
            if (RecordUnmatchedTracks)
                unmatchedCapture = new(retained[0], sessionId, PlayerIdentitySettings.Normalize(playerCodeProvider()), confirmed, worldId: store.DrivingWorldId);
        }
        foreach (var sample in retained)
        {
            ObserveMatchGeometry(sample);
            if (acquired) unmatchedCapture?.Observe(sample);
        }
        return acquired;
    }

    private double AutomaticMatchTravelLimitMeters()
    {
        var shortestEligibleRoute = automaticMatchCandidates.Values
            .Where(candidate => !candidate.IsEliminated)
            .Select(candidate => candidate.Saved.Track.LengthMeters)
            .DefaultIfEmpty(AutomaticMatchMaximumTravelMeters)
            .Min();
        return Math.Min(
            automaticMatchHasSharedStart ? SharedStartMaximumTravelMeters : AutomaticMatchMaximumTravelMeters,
            Math.Max(300, shortestEligibleRoute * 0.97));
    }

    private bool CanStartAutomaticTrackIdentification(Vector3F position) =>
        compatibleTracks.Any(candidate => candidate.IsStartEligible(position, allowMidRouteStart: false));

    private void StartAutomaticTrackMatch(
        TelemetryFrame frame,
        bool allowMidRouteStart,
        bool startedAtConfirmedLine,
        string reason)
    {
        automaticMatch.Begin(allowMidRouteStart, startedAtConfirmedLine);
        automaticMatchCandidates.Clear();
        automaticMatchCoarseEliminated.Clear();
        var evaluated = compatibleTracks
            .Select(candidate => new AutomaticMatchCandidate(
                candidate,
                allowMidRouteStart,
                frame.Raw))
            .OrderBy(candidate => candidate.StartDistanceMeters)
            .ThenBy(candidate => candidate.Saved.Track.Name, StringComparer.Ordinal)
            .ToArray();
        var eligible = evaluated.Where(candidate => candidate.StartEligible).ToArray();
        automaticMatchCoarseEligibleCount = eligible.Length;
        foreach (var candidate in eligible)
            automaticMatchCandidates[candidate.Saved.Track.Id] = candidate;
        fineCandidateCursor = 0;
        SelectFineMatchCandidates(preview: true);
        foreach (var candidate in evaluated.Where(candidate => !candidate.StartEligible))
        {
            automaticMatchCoarseEliminated.Add(candidate.ToDiagnostic(
                "起点粗筛",
                candidate.EliminationReason));
        }
        LogIfInitialized(
            $"Automatic track identification started: routes={compatibleTracks.Count}, " +
            $"coarseEligible={automaticMatchCoarseEligibleCount}, " +
            $"fine={automaticMatchCandidates.Values.Count(candidate => candidate.IsFineCandidate)}, " +
            $"mode={reason}.");
        PublishTrackMatchDiagnostics(
            frame.ArrivalTime,
            automaticMatchCandidates.Count == 0 ? "起点粗筛无候选" : "粗筛完成",
            []);
    }

    private void SelectFineMatchCandidates(bool preview = false)
    {
        // Freeze both the ordering and the sample for each sweep. Changing coarse ranks
        // between batches must never skip a candidate or give it a different fork position.
        if (fineCandidateCursor == 0)
            fineSweepCandidates = automaticMatchCandidates.Values
                .Where(candidate => !candidate.IsEliminated)
                .OrderBy(candidate => candidate.CoarseQuality)
                .ThenBy(candidate => candidate.Saved.Track.Name, StringComparer.Ordinal)
                .ToArray();
        foreach (var candidate in automaticMatchCandidates.Values) candidate.IsFineCandidate = false;
        var end = Math.Min(fineCandidateCursor + MaximumFineMatchCandidates, fineSweepCandidates.Length);
        for (var i = fineCandidateCursor; i < end; i++)
            fineSweepCandidates[i].IsFineCandidate = !fineSweepCandidates[i].IsEliminated;
        fineSweepComplete = end == fineSweepCandidates.Length;
        if (!preview) fineCandidateCursor = fineSweepComplete ? 0 : end;
    }

    private static bool IsAutomaticMatchConfident(
        AutomaticMatchCandidate best,
        AutomaticMatchCandidate[] ranked)
    {
        var tolerance = Math.Max(8, best.EffectiveToleranceMeters * 0.75);
        if (!best.LastProjectionValid || best.ValidObservations < 10 ||
            best.ValidRatio < 0.80 ||
            best.ProgressMeters < best.RequiredProgressMeters ||
            best.MeanDistanceMeters > tolerance)
        {
            return false;
        }

        // Grid offsets bias cumulative distance and progress before both routes are acquired.
        // While both projections still share the same corridor, neither is identity evidence.
        for (var index = 1; index < ranked.Length; index++)
        {
            var other = ranked[index];
            if (best.SharesStartWith(other)) return false;
            if (other.HasLostRoute) continue;
            var qualityMargin = other.Quality - best.Quality;
            var progressLead = best.ProgressMeters - other.ProgressMeters;
            if (!(qualityMargin >= 6 || qualityMargin >= 3 && progressLead >= 40)) return false;
        }
        return true;
    }

    private void LockAutomaticTrackMatch(
        AutomaticMatchCandidate winner,
        AutomaticMatchCandidate? runnerUp,
        DateTimeOffset matchedAt)
    {
        var deferRecordingUntilNextStart =
            automaticMatchStartedMidLap ||
            (!automaticMatchStartedAtConfirmedLine &&
             winner.Saved.Track.LayoutKind == TrackLayoutKind.Circuit);
        track = winner.Saved.Track;
        trackSpatialIndex = winner.Saved.RouteSpatialIndex;
        sectors = winner.Saved.Sectors;
        sectorStartTimes = new double[sectors.Count];
        completedSectorTimes = new double?[sectors.Count];
        incompatibleTrackName = null;
        forceTrackLearning = false;
        automaticMatchLocked = true;
        automaticMatchRejected = false;
        automaticMatchStarted = false;
        store.SetAppSetting(selectionSettingKey, track.Id.ToString());
        ReloadVisibleLaps();

        if (deferRecordingUntilNextStart)
        {
            currentSamples.Clear();
            projectionIndex = 0;
            confidentProjectionCount = 0;
            validProjectionSamples = 0;
            lifecycle.InvalidProjectionTimes.Clear();
            lastS = 0;
            lapArmed = false;
            waitingForInitialStartLine = true;
        }
        else
        {
            var firstFrame = automaticMatchFrames[0];
            BeginLap(firstFrame.Raw.CurrentLap, firstFrame.Raw.LastLap, firstFrame.ArrivalTime);
            lapArmed = true;
            waitingForInitialStartLine = false;
            ReplayAutomaticMatchFrames();
        }
        trackMatchEverPlausible = true;
        currentTrackGeometryPlausible = true;
        ResetSevereDeviationEvidence();

        LogIfInitialized(
            $"Automatic track identified {track.Name} ({track.Id}): valid={winner.ValidRatio:P0}, " +
            $"mean={winner.MeanDistanceMeters:0.0}m, progress={winner.ProgressMeters:0}m, " +
            $"runnerUp={(runnerUp is null ? "none" : $"{runnerUp.Saved.Track.Name}/{runnerUp.Quality:0.0}")}, " +
            $"recording={(deferRecordingUntilNextStart ? "next-start" : "current-run")}.");
        Volatile.Write(ref trackMatchDiagnostics, new TrackMatchDiagnostics(
            matchedAt,
            "已锁定",
            compatibleTracks.Count,
            automaticMatchCoarseEligibleCount,
            1,
            [winner.ToDiagnostic("已锁定")],
            automaticMatchCoarseEliminated.Take(3).ToArray()));
        automaticMatchFrames.Clear();
        automaticMatchCandidates.Clear();
    }

    private void ReplayAutomaticMatchFrames()
    {
        if (track is null) return;
        projectionIndex = 0;
        confidentProjectionCount = 0;
        validProjectionSamples = 0;
        lifecycle.InvalidProjectionTimes.Clear();
        lastS = 0;
        foreach (var frame in automaticMatchFrames)
        {
            var raw = frame.Raw;
            var projection = TrackAlgorithms.ProjectConstrained(
                track.Points,
                raw.Position.X,
                raw.Position.Y,
                raw.Position.Z,
                projectionIndex,
                searchAhead: 48);
            var valid = projection.IsValid &&
                        projection.DistanceMeters <= track.MatchingToleranceMeters &&
                        projection.ElevationErrorMeters <= 10;
            if (!valid)
            {
                lifecycle.InvalidProjectionTimes.Add(raw.CurrentLap);
                continue;
            }

            projectionIndex = projection.SegmentIndex;
            lastS = projection.S;
            confidentProjectionCount++;
            validProjectionSamples++;
            currentSamples.Add(new LapSample(
                projection.S,
                raw.CurrentLap,
                raw.Speed,
                raw.CurrentEngineRpm,
                raw.Gear,
                frame.Normalized.AccelRatio,
                frame.Normalized.BrakeRatio,
                0,
                raw.Position.X,
                raw.Position.Y,
                raw.Position.Z,
                CaptureDynamics(raw)));
            UpdateSectorProgress(CurrentSectorIndex(), raw.CurrentLap, false);
        }
    }

    private static LapDynamics CaptureDynamics(Fh6RawTelemetry raw) => new(
        Math.Clamp(raw.Steer / 127d, -1, 1),
        raw.TireSlipRatio,
        raw.TireSlipAngle,
        raw.TireCombinedSlip);

    private void PublishAutomaticMatching(
        TelemetryFrame frame,
        AutomaticMatchCandidate? best,
        AutomaticMatchCandidate? second)
    {
        var placeholders = Enumerable.Range(0, 4)
            .Select(index => new SectorComparison(index, null, null, null, null, SectorColorState.Gray, index == 0))
            .ToArray();
        var confidence = best?.Confidence(second) ?? 0;
        var candidateText = best is null
            ? "正在识别赛道…"
            : $"候选：{best.Saved.Track.Name} · 已验证 {best.ProgressMeters:0} m";
        PublishCompetitionState(new LapHudState(
            frame.ArrivalTime,
            frame.Source,
            true,
            TrackLearningPhase.MatchingTrack,
            candidateText,
            "继续沿比赛路线驾驶。",
            best is null ? TrackMatchState.Unknown : TrackMatchState.Candidate,
            confidence,
            "正在识别赛事",
            0,
            placeholders,
            Math.Clamp(automaticMatchTravelMeters / AutomaticMatchTravelLimitMeters(), 0, 0.95),
            0,
            false));
    }

    private void PublishAutomaticMatchRejected(TelemetryFrame frame)
    {
        var placeholders = Enumerable.Range(0, 4)
            .Select(index => new SectorComparison(index, null, null, null, null, SectorColorState.Gray, index == 0))
            .ToArray();
        PublishCompetitionState(new LapHudState(
            frame.ArrivalTime,
            frame.Source,
            true,
            TrackLearningPhase.MatchingTrack,
            AutomaticMatchRejectedStatus,
            AutomaticMatchRejectedInstruction,
            TrackMatchState.Unknown,
            0,
            AutomaticMatchRejectedTrackName,
            0,
            placeholders,
            0,
            0,
            false));
    }

    private void PublishTrackMatchDiagnostics(
        DateTimeOffset updatedAt,
        string state,
        IReadOnlyList<AutomaticMatchCandidate> ranked)
    {
        var orderedActive = (ranked.Count > 0
                ? ranked
                : automaticMatchCandidates.Values
                    .Where(candidate => candidate.IsFineCandidate && !candidate.IsEliminated)
                    .OrderBy(candidate => candidate.CoarseQuality)
                    .ToArray())
            .Take(3)
            .Select(candidate => candidate.ToDiagnostic("精匹配"))
            .ToArray();
        var eliminated = automaticMatchCandidates.Values
            .Where(candidate => candidate.IsEliminated)
            .OrderBy(candidate => candidate.StartDistanceMeters)
            .Select(candidate => candidate.ToDiagnostic("已淘汰"))
            .Concat(automaticMatchCandidates.Values
                .Where(candidate => !candidate.IsEliminated && !candidate.IsFineCandidate)
                .OrderBy(candidate => candidate.CoarseQuality)
                .Select(candidate => candidate.ToDiagnostic(
                    "粗筛候补",
                    "本帧未进入精匹配集合，等待轮到该路线")))
            .Concat(automaticMatchCoarseEliminated)
            .Take(3)
            .ToArray();

        Volatile.Write(ref trackMatchDiagnostics, new TrackMatchDiagnostics(
            updatedAt,
            state,
            compatibleTracks.Count,
            automaticMatchCoarseEligibleCount,
            automaticMatchCandidates.Values.Count(candidate =>
                candidate.IsFineCandidate && !candidate.IsEliminated),
            orderedActive,
            eliminated));
    }

    private void UpdateAutomaticMatchGeometryPlausibility(Vector3F position)
    {
        if (automaticMatchStarted || automaticMatchRejected) return;
        currentTrackGeometryPlausible = compatibleTracks.Any(candidate =>
        {
            var margin = StartGateMeters(candidate.Track);
            return position.X >= candidate.Track.MinX - margin && position.X <= candidate.Track.MaxX + margin &&
                   position.Y >= candidate.Track.MinY - margin && position.Y <= candidate.Track.MaxY + margin &&
                   position.Z >= candidate.Track.MinZ - margin && position.Z <= candidate.Track.MaxZ + margin;
        });
        if (currentTrackGeometryPlausible) trackMatchEverPlausible = true;
    }

    private int CurrentSectorIndex() =>
        sectors.Count == 0
            ? 0
            : Math.Clamp(sectors.ToList().FindLastIndex(sector => lastS >= sector.StartS), 0, sectors.Count - 1);

    private static double StartGateMeters(TrackTemplate candidate) =>
        Math.Max(30, candidate.MatchingToleranceMeters * 2);

    private static bool IsProjectionValid(TrackTemplate candidate, ProjectionResult projection) =>
        projection.IsValid &&
        projection.DistanceMeters <= candidate.MatchingToleranceMeters &&
        projection.ElevationErrorMeters <= 10;

    private static double SevereDeviationDistanceMeters(TrackTemplate candidate) =>
        Math.Max(
            candidate.Category switch
            {
                "越野" => 250,
                "泥地" => 180,
                "山道" => 150,
                _ => 120
            },
            candidate.MatchingToleranceMeters * 6);

    private static TimeSpan SevereDeviationDuration(TrackTemplate candidate) =>
        candidate.Category switch
        {
            "越野" => TimeSpan.FromSeconds(3),
            "泥地" => TimeSpan.FromSeconds(2.5),
            _ => TimeSpan.FromSeconds(2)
        };

    private static double SevereDeviationTravelMeters(TrackTemplate candidate) =>
        candidate.Category switch
        {
            "越野" => 100,
            "泥地" => 75,
            _ => 50
        };

    private bool ObserveSevereDeviation(TelemetryFrame frame)
    {
        if (track is null) return false;
        var position = frame.Raw.Position;
        var deviationDistance = SevereDeviationDistanceMeters(track);
        var nearest = trackSpatialIndex?.ProjectNearest(
            position.X,
            position.Y,
            position.Z,
            deviationDistance) ?? ProjectionResult.Invalid;
        if (nearest.IsValid && nearest.DistanceMeters <= deviationDistance)
        {
            ResetSevereDeviationEvidence();
            return false;
        }

        if (severeDeviationStartedAt is null)
        {
            severeDeviationStartedAt = frame.ArrivalTime;
            severeDeviationPreviousPosition = position;
            severeDeviationTravelMeters = 0;
            return false;
        }

        if (severeDeviationPreviousPosition is Vector3F previous)
        {
            var dx = position.X - previous.X;
            var dy = position.Y - previous.Y;
            var dz = position.Z - previous.Z;
            var movement = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
            if (movement is > 0.05 and < 100) severeDeviationTravelMeters += movement;
        }
        severeDeviationPreviousPosition = position;

        return frame.ArrivalTime - severeDeviationStartedAt.Value >= SevereDeviationDuration(track) &&
               severeDeviationTravelMeters >= SevereDeviationTravelMeters(track);
    }

    private void RestartAutomaticTrackMatchAfterSevereDeviation(TelemetryFrame frame)
    {
        if (track is null) return;
        var rejectedTrack = track;
        var duration = severeDeviationStartedAt is DateTimeOffset startedAt
            ? frame.ArrivalTime - startedAt
            : TimeSpan.Zero;
        LogIfInitialized(
            $"Severe route deviation invalidated {rejectedTrack.Name} ({rejectedTrack.Id}) after " +
            $"{duration.TotalSeconds:0.0}s/{severeDeviationTravelMeters:0}m; restarting identification from the current route.");
        RecordDiagnostic(
            "track.rematch",
            $"赛道“{rejectedTrack.Name}”出现持续大幅偏离，程序已重新开始识别。",
            true,
            frame.ArrivalTime,
            new Dictionary<string, string>
            {
                ["trackId"] = rejectedTrack.Id.ToString(),
                ["durationSeconds"] = duration.TotalSeconds.ToString("0.0"),
                ["travelMeters"] = severeDeviationTravelMeters.ToString("0.0")
            });

        track = null;
        trackSpatialIndex = null;
        sectors = [];
        sectorStartTimes = [];
        completedSectorTimes = [];
        currentSamples.Clear();
        lock (lapGate)
        {
            visibleLaps.Clear();
            visibleLapDetails.Clear();
        }
        projectionIndex = 0;
        confidentProjectionCount = 0;
        validProjectionSamples = 0;
        lifecycle.InvalidProjectionTimes.Clear();
        lastS = 0;
        lapArmed = false;
        waitingForInitialStartLine = true;
        heldComparisons = null;
        ClearCumulativeHistoricalDeltaDisplay();
        currentLapInvalidated = false;
        observedSectorIndex = 0;
        trackMatchEverPlausible = false;
        currentTrackGeometryPlausible = true;
        store.SetAppSetting(selectionSettingKey, string.Empty);
        ResetAutomaticMatchState();
        StartAutomaticTrackMatch(
            frame,
            allowMidRouteStart: true,
            startedAtConfirmedLine: false,
            reason: "severe-deviation/all-layouts");
        ObserveAutomaticTrackMatch(frame, confirmedStartCrossing: false);
    }

    private void ResetSevereDeviationEvidence()
    {
        severeDeviationStartedAt = null;
        severeDeviationTravelMeters = 0;
        severeDeviationPreviousPosition = null;
    }

    private void AddCapturePoint(Vector3F position)
    {
        var point = new TrackPoint(position.X, position.Y, position.Z, 0, 0, 0);
        if (capture.Count == 0 || capture[^1].DistanceSquaredTo(point) >= 4) capture.Add(point);
    }

    private bool CompleteTemplate(TelemetrySourceKind source, TrackLayoutKind layoutKind)
    {
        if (layoutKind == TrackLayoutKind.Circuit &&
            capture.Count > 1 && capture[^1].DistanceSquaredTo(capture[0]) > 0.25)
        {
            capture.Add(capture[0]);
        }
        var name = source == TelemetrySourceKind.Simulator
            ? layoutKind == TrackLayoutKind.Circuit ? "模拟环道" : "模拟定点赛道"
            : $"学习赛道 {DateTime.Now:MM-dd HH:mm}";
        try
        {
            var template = TrackAlgorithms.BuildTemplate(name, capture, layoutKind: layoutKind) with
            {
                WorldId = store.DrivingWorldId,
                Source = TelemetryDataPartition.TrackSource(source)
            };
            var definitions = TrackAlgorithms.CreateSectors(template);
            store.SaveTrack(template, definitions);
            track = template;
            sectors = definitions;
        }
        catch (Exception error) when (forceTrackLearning && error is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException)
        {
            // Leave the telemetry consumer alive. This failed capture must not be retried
            // against the same partial route at every subsequent crossing.
            CancelTrackLearning();
            manualEnrollment = new(TrackEnrollmentStep.SaveFailed);
            LogIfInitialized($"Could not save a manually learned route: {error.Message}");
            return false;
        }
        sectorStartTimes = new double[sectors.Count];
        completedSectorTimes = new double?[sectors.Count];
        compatibleTracks.RemoveAll(candidate => candidate.Track.Id == track.Id);
        var compatibleTrack = new CompatibleTrack(track, sectors);
        compatibleTracks.Add(compatibleTrack);
        trackSpatialIndex = compatibleTrack.RouteSpatialIndex;
        if (forceTrackLearning)
            manualEnrollment = new(layoutKind == TrackLayoutKind.Circuit
                ? TrackEnrollmentStep.CircuitSaved : TrackEnrollmentStep.SprintSaved);
        store.SetAppSetting(selectionSettingKey, track.Id.ToString());
        forceTrackLearning = false;
        automaticMatchLocked = true;
        incompatibleTrackName = null;
        ReloadVisibleLaps();
        capture.Clear();
        captureArmed = false;
        captureStartConfirmed = false;
        captureEligibleForPointToPointFinish = false;
        confidentProjectionCount = 0;
        projectionIndex = 0;
        LogIfInitialized($"Learned {track.LayoutKind} route {track.Id} with {track.Points.Count} points and {sectors.Count} sectors.");
        return true;
    }

    private void BeginLap(double currentLap, float lastLap, DateTimeOffset arrivalTime)
    {
        lifecycle.BeginLap(currentLap, lastLap, arrivalTime, sectors.Count);
        ResetLiveCumulativeHistoricalDelta();
        BeginDeltaLap();
    }

    private LapRecord? CompleteLap(TelemetryFrame frame)
    {
        if (track is null) return null;
        if (track.Id == recordedSessionTrackId) return CompleteRecordedLap(frame);
        var projectionRatio = validProjectionSamples / (double)Math.Max(1, validProjectionSamples + invalidProjectionSamples);
        var lapProjectionValid = projectionRatio >= 0.95 && !currentLapInvalidated;
        var sampledTotal = currentSamples.Count == 0 ? 0 : currentSamples.Max(sample => sample.ElapsedSeconds);
        var resolvedTime = ResolveCompletedLapTime(frame.Raw, sampledTotal);
        var totalSeconds = resolvedTime.Seconds;
        var lastLapChanged = frame.Raw.LastLap > 0 &&
                             Math.Abs(frame.Raw.LastLap - lastLapValueAtLapStart) > 0.0005f;
        var timingDifference = lastLapChanged
            ? Math.Abs(frame.Raw.LastLap - totalSeconds)
            : 0;
        var timingTolerance = Math.Max(2, totalSeconds * 0.05);
        if (lastLapChanged && timingDifference > timingTolerance)
        {
            RecordDiagnostic(
                "lap.lastlap-difference",
                "FH6 LastLap 与程序结算成绩差异超过允许范围。",
                true,
                frame.ArrivalTime,
                new Dictionary<string, string>
                {
                    ["lastLap"] = frame.Raw.LastLap.ToString("0.000"),
                    ["resolved"] = totalSeconds.ToString("0.000"),
                    ["sampled"] = sampledTotal.ToString("0.000"),
                    ["difference"] = timingDifference.ToString("0.000"),
                    ["source"] = resolvedTime.Source
                });
        }
        var times = new List<LapSegment>();
        for (var index = 0; index < sectors.Count; index++)
        {
            var duration = EstimateSectorTime(index) ?? 0;
            times.Add(new LapSegment(index, duration, lapProjectionValid && duration > 0));
        }
        AdjustFinalSectorTime(times, totalSeconds);

        var lapIsValid = lapProjectionValid && times.All(segment => segment.IsValid);
        var persistedSamples = DownsampleForStorage(currentSamples);
        var lap = new LapRecord(
            Guid.NewGuid(), track.Id, track.Direction, TrackAlgorithms.SectorSchemaVersion, sessionId,
            VehicleProfileFingerprint.FromFrame(frame), lapStartedAt,
            totalSeconds,
            lapIsValid,
            lapIsValid ? null : currentLapInvalidated ? "rewind-crossed-lap-boundary" :
                lapProjectionValid ? "sector-coverage-incomplete" : $"projection-low-confidence ({projectionRatio:P0})",
            times,
            persistedSamples,
            PlayerIdentitySettings.Normalize(playerCodeProvider()))
        {
            TrackRevision = LapTrackRevision.Create(track),
            SessionInfo = new LapSessionInfo(sessionId, LapSessionKind.GameRace)
        };
        RegisterVisibleLap(lap);
        QueuePersistence(LapPersistenceCommand.Save(lap));
        LogIfInitialized(
            $"Queued lap {lap.Id}: session={sessionId}, total={lap.TotalSeconds:0.000}, timing={resolvedTime.Source}, " +
            $"sampled={sampledTotal:0.000}, current={frame.Raw.CurrentLap:0.000}, last={frame.Raw.LastLap:0.000}, race={frame.Raw.CurrentRaceTime:0.000}, " +
            $"valid={lap.IsValid}, storedSamples={lap.Samples.Count}, liveSamples={currentSamples.Count}, reason={lap.InvalidReason ?? "none"}.");
        return lap;
    }

    private static void AdjustFinalSectorTime(IList<LapSegment> segments, double total)
    {
        var correction = total - segments.Sum(segment => segment.TimeSeconds);
        if (segments.Count > 0 && segments.All(segment => segment.TimeSeconds > 0) &&
            Math.Abs(correction) <= Math.Max(1, total * .03) && segments[^1].TimeSeconds + correction > 0)
            segments[^1] = segments[^1] with { TimeSeconds = segments[^1].TimeSeconds + correction };
    }

    private void ObserveDelayedLapResult(TelemetryFrame frame, bool changed, bool rewound)
    {
        if (lifecycle.AwaitingOfficialResult is not { } pending) return;
        var raw = frame.Raw;
        if (rewound || (!lifecycle.AwaitingCircuitClockReset && raw.CurrentLap > 2) || pending.SessionId != sessionId)
        {
            lifecycle.AwaitingOfficialResult = null;
            return;
        }
        if (!changed) return;
        lifecycle.AwaitingOfficialResult = null;
        if (Math.Abs(raw.LastLap - pending.TotalSeconds) > Math.Max(2, pending.TotalSeconds * .05)) return;
        lastLapValueAtLapStart = raw.LastLap;
        if (Math.Abs(raw.LastLap - pending.TotalSeconds) <= .00001) return;
        var segments = pending.Segments.ToArray();
        AdjustFinalSectorTime(segments, raw.LastLap);
        var corrected = pending with { TotalSeconds = raw.LastLap, Segments = segments };
        lock (lapGate)
        {
            if (!visibleLaps.Any(lap => lap.Id == pending.Id)) return;
            RegisterVisibleLap(corrected);
            if (deltaReferenceSelected && track is not null && deltaTrackId == track.Id && deltaVehicle is { } vehicle)
                deltaReference = LapDeltaAnalysis.SelectReference(track, sectors.Count, visibleLaps, vehicle, activeDeltaComparison);
        }
        QueuePersistence(default(LapPersistenceCommand) with { TimingCorrection = corrected });
        if (deltaCurveId == corrected.Id) deltaCurveId = null;
        heldComparisons = BuildCompletedComparisons(corrected);
        if (heldCumulativeHistoricalDeltaSeconds is { } delta)
            heldCumulativeHistoricalDeltaSeconds = delta + raw.LastLap - pending.TotalSeconds;
    }

    public void SelectTrack(Guid trackId)
    {
        if (store.LoadTrack(trackId) is not { } saved || !IsAnalysisCompatible(saved.Track, saved.Sectors))
            throw new InvalidOperationException("所选赛道与当前遥测来源或分段算法版本不兼容。");

        track = saved.Track;
        var compatibleTrack = compatibleTracks.FirstOrDefault(candidate => candidate.Track.Id == saved.Track.Id) ??
                              new CompatibleTrack(saved.Track, saved.Sectors);
        trackSpatialIndex = compatibleTrack.RouteSpatialIndex;
        sectors = saved.Sectors;
        sectorStartTimes = new double[sectors.Count];
        completedSectorTimes = new double?[sectors.Count];
        forceTrackLearning = false;
        manualEnrollment = null;
        incompatibleTrackName = null;
        store.SetAppSetting(selectionSettingKey, track.Id.ToString());
        ReloadVisibleLaps();
        ResetCompetitionSession();
        competitionActive = false;
        ClearRecentCompetition();
        sessionId = Guid.NewGuid();
        if (track.TimingKind == TrackTimingKind.EstateGeometry) PublishSelectedEstateHistory();
        else PublishWaitingForCompetition();
    }

    public void RefreshSelectedTrackHistory()
    {
        ReloadVisibleLaps();
        if (track?.TimingKind == TrackTimingKind.EstateGeometry) PublishSelectedEstateHistory();
    }

    public Task FlushPendingLapsAsync() => persistence.FlushAsync();

    public TrackCorrectionResult CorrectTrackMatch(Guid trackId)
    {
        if (!competitionActive)
            throw new InvalidOperationException("赛道识别纠错只能应用于当前正在进行的比赛。");
        if (store.LoadTrack(trackId) is not { } saved || !IsCompatible(saved.Track, saved.Sectors))
            throw new InvalidOperationException("所选赛道与当前遥测来源或分段算法版本不兼容。");

        FinishUnmatchedCapture(false);
        recordedSessionTrackId = null;
        var previousTrackName = track?.Name;
        var compatibleTrack = compatibleTracks.FirstOrDefault(candidate => candidate.Track.Id == saved.Track.Id) ??
                              new CompatibleTrack(saved.Track, saved.Sectors);
        track = saved.Track;
        trackSpatialIndex = compatibleTrack.RouteSpatialIndex;
        sectors = saved.Sectors;
        sectorStartTimes = new double[sectors.Count];
        completedSectorTimes = new double?[sectors.Count];
        forceTrackLearning = false;
        manualEnrollment = null;
        incompatibleTrackName = null;
        automaticMatchLocked = true;
        automaticMatchRejected = false;
        automaticMatchStarted = false;
        automaticMatchCandidates.Clear();
        automaticMatchCoarseEliminated.Clear();
        automaticMatchFrames.Clear();
        currentSamples.Clear();
        projectionIndex = 0;
        confidentProjectionCount = 0;
        validProjectionSamples = 0;
        lifecycle.InvalidProjectionTimes.Clear();
        lastS = 0;
        lapArmed = false;
        waitingForInitialStartLine = true;
        currentLapInvalidated = false;
        observedSectorIndex = 0;
        trackMatchEverPlausible = true;
        currentTrackGeometryPlausible = true;
        ResetSevereDeviationEvidence();
        store.SetAppSetting(selectionSettingKey, string.Empty);
        ReloadVisibleLaps();

        var selectedDiagnostic = new TrackMatchCandidateDiagnostic(
            saved.Track.Id,
            saved.Track.Name,
            saved.Track.LayoutKind,
            saved.Track.Category,
            saved.Track.LengthMeters,
            "用户纠正",
            null,
            null,
            0,
            1,
            null);
        Volatile.Write(ref trackMatchDiagnostics, new TrackMatchDiagnostics(
            DateTimeOffset.UtcNow,
            "已由用户纠正",
            compatibleTracks.Count,
            1,
            1,
            [selectedDiagnostic],
            []));
        if (Volatile.Read(ref currentCompetitionSnapshot) is { } current)
        {
            PublishCompetitionState(current with
            {
                Phase = TrackLearningPhase.ComparingLaps,
                Status = "赛道已由用户纠正。",
                Instruction = "为保证圈速完整，将从下次经过起点后开始记录。",
                MatchState = TrackMatchState.Confirmed,
                MatchConfidence = 1,
                TrackName = saved.Track.Name,
                CurrentSector = 0,
                Sectors = []
            });
        }

        LogIfInitialized(
            $"Track identification corrected by user: from={previousTrackName ?? "none"}, " +
            $"to={saved.Track.Name} ({saved.Track.Id}), session={sessionId}; recording=next-start.");
        RecordDiagnostic(
            "track.user-correction",
            $"用户将当前比赛赛道纠正为“{saved.Track.Name}”。",
            true,
            DateTimeOffset.UtcNow,
            new Dictionary<string, string>
            {
                ["trackId"] = saved.Track.Id.ToString(),
                ["previousTrack"] = previousTrackName ?? string.Empty,
                ["sessionId"] = sessionId.ToString()
            });
        return new TrackCorrectionResult(
            saved.Track.Id,
            saved.Track.Name,
            previousTrackName,
            $"已纠正为“{saved.Track.Name}”。为避免保存不完整圈速，将从下次经过起点后开始记录。");
    }

    public void ClearTrackSelection()
    {
        track = null;
        trackSpatialIndex = null;
        sectors = [];
        sectorStartTimes = [];
        completedSectorTimes = [];
        forceTrackLearning = false;
        manualEnrollment = null;
        incompatibleTrackName = null;
        lock (lapGate)
        {
            visibleLaps.Clear();
            visibleLapDetails.Clear();
        }
        store.SetAppSetting(selectionSettingKey, string.Empty);
        ResetCompetitionSession();
        competitionActive = false;
        ClearRecentCompetition();
        sessionId = Guid.NewGuid();
        PublishWaitingForCompetition();
    }

    public void DeleteLap(Guid lapId)
    {
        lock (lapGate)
        {
            if (visibleLaps.All(lap => lap.Id != lapId)) return;
        }
        lock (lapGate)
        {
            visibleLaps.RemoveAll(lap => lap.Id == lapId);
            visibleLapDetails.Remove(lapId);
        }
        QueuePersistence(LapPersistenceCommand.Delete(lapId));
    }

    public void DeleteTrackLaps(
        Guid trackId,
        bool deleteHistoricalBests,
        IReadOnlySet<int>? performanceClasses = null)
    {
        if (performanceClasses is { Count: 0 }) return;
        LapSummary[] trackLaps;
        lock (lapGate)
        {
            trackLaps = visibleLaps.Where(lap => lap.TrackId == trackId).ToArray();
        }
        if (trackLaps.Length == 0)
        {
            trackLaps = store.LoadLapHistory(trackId).ToArray();
        }

        var targetedLaps = trackLaps
            .Where(lap => performanceClasses is null || performanceClasses.Contains(lap.Vehicle.CarClass))
            .ToArray();
        var preserveLapIds = deleteHistoricalBests
            ? []
            : targetedLaps
                .Where(lap => lap.IsValid)
                .GroupBy(lap => lap.Vehicle.CarClass)
                .Select(group => group
                    .OrderBy(lap => lap.TotalSeconds)
                    .ThenBy(lap => lap.StartedAt)
                    .ThenBy(lap => lap.Id)
                    .First().Id)
                .ToArray();
        var preserved = preserveLapIds.ToHashSet();
        lock (lapGate)
        {
            visibleLaps.RemoveAll(lap =>
                lap.TrackId == trackId &&
                (performanceClasses is null || performanceClasses.Contains(lap.Vehicle.CarClass)) &&
                !preserved.Contains(lap.Id));
            foreach (var lapId in visibleLapDetails
                         .Where(pair =>
                             pair.Value.TrackId == trackId &&
                             (performanceClasses is null ||
                              performanceClasses.Contains(pair.Value.Vehicle.CarClass)) &&
                             !preserved.Contains(pair.Key))
                         .Select(pair => pair.Key)
                         .ToArray())
                visibleLapDetails.Remove(lapId);
        }
        QueuePersistence(LapPersistenceCommand.DeleteTrack(
            trackId,
            performanceClasses?.Order().ToArray(),
            preserveLapIds));
    }

    public void ResetTrackLearning()
    {
        FinishUnmatchedCapture(false);
        recordedSessionTrackId = null;
        forceTrackLearning = true;
        manualEnrollment = new(TrackEnrollmentStep.Prepared);
        track = null;
        trackSpatialIndex = null;
        sectors = [];
        sectorStartTimes = [];
        completedSectorTimes = [];
        capture.Clear();
        currentSamples.Clear();
        lock (lapGate)
        {
            visibleLaps.Clear();
            visibleLapDetails.Clear();
        }
        previousLapNumber = null;
        previousCurrentLap = null;
        previousCurrentRaceTime = null;
        previousLastLap = null;
        lastLapValueAtLapStart = 0;
        lastRewindLapTime = null;
        lastCompetitionFrame = null;
        lastCrossingAt = DateTimeOffset.MinValue;
        captureArmed = false;
        captureStartConfirmed = false;
        captureEligibleForPointToPointFinish = false;
        lapArmed = false;
        waitingForInitialStartLine = true;
        competitionActive = false;
        competitionSignalSuspended = false;
        projectionIndex = 0;
        confidentProjectionCount = 0;
        validProjectionSamples = 0;
        lifecycle.InvalidProjectionTimes.Clear();
        heldComparisons = null;
        ClearCumulativeHistoricalDeltaDisplay();
        currentLapInvalidated = false;
        incompatibleTrackName = null;
        ClearRecentCompetition();
        store.SetAppSetting(selectionSettingKey, string.Empty);
        PublishWaitingForCompetition();
    }

    public void CancelTrackLearning()
    {
        manualEnrollment = null;
        forceTrackLearning = false;
        track = null;
        trackSpatialIndex = null;
        sectors = [];
        sectorStartTimes = [];
        completedSectorTimes = [];
        capture.Clear();
        currentSamples.Clear();
        ResetCompetitionSession();
        competitionActive = false;
        ClearRecentCompetition();
        sessionId = Guid.NewGuid();
        PublishWaitingForCompetition();
    }

    public void RenameCurrentTrack(Guid trackId, string name)
    {
        lock (recordedRouteManagementGate)
        {
            RefreshTrackMetadata();
            if (track?.Id == trackId) track = track with { Name = name.Trim() };
        }
    }

    public void DeleteCustomTrack(Guid trackId)
    {
        lock (recordedRouteManagementGate)
        {
            // Drain earlier writes before deleting their parent row.
            persistence.FlushAsync().GetAwaiter().GetResult();
            store.DeleteTrack(trackId);
            RefreshTrackMetadata();
        }
    }

    private void RefreshTrackMetadata()
    {
        var version = store.TrackMetadataVersion;
        if (trackMetadataVersion == version) return;
        var names = store.DrivingTracks(expectedTrackSource).ToDictionary(item => item.Id, item => item.Name);
        foreach (var saved in compatibleTracks)
        {
            if (names.TryGetValue(saved.Track.Id, out var name)) saved.Rename(name);
            else automaticMatchCandidates.Remove(saved.Track.Id);
        }
        compatibleTracks.RemoveAll(saved => !names.ContainsKey(saved.Track.Id));
        foreach (var (id, saved) in recordedReferences)
        {
            if (!names.TryGetValue(id, out var name)) recordedReferences.TryRemove(id, out _);
            else if (saved.Track.Name != name) recordedReferences[id] = (saved.Track with { Name = name }, saved.Sectors);
        }
        if (track is not null)
        {
            if (names.TryGetValue(track.Id, out var name)) track = track with { Name = name };
            else
            {
                DiscardUnmatchedCapture();
                ClearTrackSelection();
            }
        }
        trackMetadataVersion = version;
    }

    private void PublishWaitingForCompetition(TelemetryFrame? frame = null)
    {
        var placeholders = Enumerable.Range(0, 4)
            .Select(index => new SectorComparison(index, null, null, null, null, SectorColorState.Gray, index == 0))
            .ToArray();
        var sessionPreserved = competitionActive && competitionSignalSuspended;
        if (!sessionPreserved && !competitionActive) Volatile.Write(ref currentCompetitionSnapshot, null);
        Volatile.Write(ref snapshot, new LapHudState(
            frame?.ArrivalTime ?? DateTimeOffset.UtcNow, frame?.Source ?? TelemetrySourceKind.Live,
            false, TrackLearningPhase.WaitingForCompetition,
            sessionPreserved ? "比赛已暂停；当前圈已保留。" : "等待比赛。",
            sessionPreserved
                ? "返回驾驶后继续。"
                : "进入赛事后自动识别赛道。",
            TrackMatchState.Unknown, 0, track?.Name ??
                (incompatibleTrackName is null ? "等待比赛" : $"需重新学习：{incompatibleTrackName}"),
            0, placeholders, 0, VisibleLapCount, false)
        {
            CompetitionSessionId = sessionId,
            CurrentLapSeconds = Math.Max(0, frame?.Raw.CurrentLap ?? 0)
        });
    }

    private void PublishSelectedEstateHistory()
    {
        if (track?.TimingKind != TrackTimingKind.EstateGeometry) return;
        Volatile.Write(ref currentCompetitionSnapshot, null);
        var placeholders = Enumerable.Range(0, Math.Max(1, sectors.Count))
            .Select(index => new SectorComparison(index, null, null, null, null, SectorColorState.Gray, false))
            .ToArray();
        Volatile.Write(ref snapshot, new LapHudState(
            DateTimeOffset.UtcNow,
            TelemetrySourceKind.Live,
            false,
            TrackLearningPhase.ComparingLaps,
            "正在查看地产环道圈速。",
            "地产计时请在“赛道”页手动启动；这里用于筛选、比较和导出已保存的单圈数据。",
            TrackMatchState.Confirmed,
            1,
            track.Name,
            0,
            placeholders,
            1,
            VisibleLapCount,
            false)
        {
            CompetitionSessionId = sessionId
        });
    }

    private void PublishLearning(TelemetryFrame frame, TrackLearningPhase phase, string status, string instruction, double progress)
    {
        var placeholders = Enumerable.Range(0, 4)
            .Select(index => new SectorComparison(index, null, null, null, null, SectorColorState.Gray, index == 0))
            .ToArray();
        PublishCompetitionState(new LapHudState(
            frame.ArrivalTime, frame.Source, true, phase, status, instruction,
            TrackMatchState.Unknown, 0, "正在学习新赛道", 0, placeholders, progress, VisibleLapCount, true));
    }

    private void PublishAwaitingStartLine(TelemetryFrame frame)
    {
        var automaticIdentificationPending =
            !forceTrackLearning && compatibleTracks.Count > 0 && !automaticMatchLocked;
        var placeholders = Enumerable.Range(
                0,
                automaticIdentificationPending ? 4 : Math.Max(4, sectors.Count))
            .Select(index => new SectorComparison(index, null, null, null, null, SectorColorState.Gray, index == 0))
            .ToArray();
        PublishCompetitionState(new LapHudState(
            frame.ArrivalTime, frame.Source, true, TrackLearningPhase.WaitingForStartLine,
            automaticIdentificationPending
                ? "等待起点，随后自动识别赛道。"
                : "等待首次通过起终点线。",
            automaticIdentificationPending
                ? "比赛开始后自动识别。"
                : "计时开始后自动记录。",
            TrackMatchState.Unknown, 0,
            automaticIdentificationPending ? "等待识别赛事" : track?.Name ?? "等待起终点线", 0,
            placeholders, 0, automaticIdentificationPending ? 0 : VisibleLapCount, false));
    }

    private void PublishComparison(TelemetryFrame frame, TrackMatchState matchState, int currentSector, bool validProjection)
    {
        if (track is null) return;
        EnsureDeltaReference(frame);
        var showingPreviousLap = heldComparisons is not null && frame.ArrivalTime < holdComparisonsUntil;
        if (!showingPreviousLap)
        {
            heldComparisons = null;
        }

        var performanceClass = PerformanceClassCatalog.Resolve(frame.Raw.CarClass, frame.Raw.CarPerformanceIndex);
        if (currentSector > 0 && currentSector != liveCumulativeHistoricalDeltaSector)
        {
            liveCumulativeHistoricalDeltaSector = currentSector;
            liveCumulativeHistoricalDeltaSeconds =
                CurrentCumulativeHistoricalDelta(currentSector);
            liveCumulativeHistoricalDeltaUntil = liveCumulativeHistoricalDeltaSeconds is null
                ? DateTimeOffset.MinValue
                : frame.ArrivalTime + LapHudDisplayTiming.CumulativeHistoricalDeltaDuration;
        }
        if (heldCumulativeHistoricalDeltaSeconds is not null &&
            frame.ArrivalTime >= heldCumulativeHistoricalDeltaUntil)
        {
            heldCumulativeHistoricalDeltaSeconds = null;
        }
        if (liveCumulativeHistoricalDeltaSeconds is not null &&
            frame.ArrivalTime >= liveCumulativeHistoricalDeltaUntil)
        {
            liveCumulativeHistoricalDeltaSeconds = null;
        }

        IReadOnlyList<SectorComparison> comparisons;
        if (showingPreviousLap)
        {
            comparisons = heldComparisons!;
            currentSector = Math.Max(0, sectors.Count - 1);
        }
        else
        {
            var liveComparisons = new List<SectorComparison>();
            for (var index = 0; index < sectors.Count; index++)
            {
                var complete = index < currentSector;
                var current = complete ? EstimateSectorTime(index) : null;
                var (sessionBest, allTimeBest) = BestVisibleSectorTimes(index, performanceClass);
                var pointToPoint = track.LayoutKind == TrackLayoutKind.PointToPoint;
                var state = SectorColorClassifier.Classify(
                    current,
                    current is not null,
                    sessionBest,
                    allTimeBest,
                    considerCurrentSessionBest: !pointToPoint);
                var reference = pointToPoint ? allTimeBest : sessionBest ?? allTimeBest;
                liveComparisons.Add(new SectorComparison(index, current, sessionBest, allTimeBest,
                    current is not null && reference is not null ? current - reference : null,
                    state, index == currentSector));
            }

            comparisons = liveComparisons;
        }

        var cumulativeDelta = heldCumulativeHistoricalDeltaSeconds ?? liveCumulativeHistoricalDeltaSeconds;
        PublishCompetitionState(new LapHudState(
            frame.ArrivalTime, frame.Source, true,
            matchState == TrackMatchState.Confirmed ? TrackLearningPhase.ComparingLaps : TrackLearningPhase.MatchingTrack,
            matchState == TrackMatchState.Confirmed ? "赛道已确认。" : "正在确认赛道…",
            matchState == TrackMatchState.Confirmed ? "完成本圈即可保存。" : "继续沿比赛路线驾驶。",
            matchState, Math.Clamp(confidentProjectionCount / 30d, 0, 1), track.Name, currentSector,
            comparisons, 1, VisibleLapCount, validProjection && !currentLapInvalidated, showingPreviousLap)
        {
            CumulativeHistoricalDeltaSeconds = cumulativeDelta,
            CumulativeDeltaIsCompletedLap = heldCumulativeHistoricalDeltaSeconds is not null,
            ContinuousDeltaEnabled = DeltaOptions.Continuous,
            ContinuousDeltaSeconds = ContinuousDelta(frame, validProjection),
            DeltaReferenceLapId = deltaReference?.Id,
            ActiveDeltaComparison = activeDeltaComparison,
            CurrentSectorProgress = LapHudDisplayTiming.SectorProgress(sectors, currentSector, lastS, showingPreviousLap)
        });
    }

    private void ResetCompetitionSession()
    {
        preRaceHistory = null;
        finishedTrackEvidence = null;
        lastCircuitCrossing = null;
        ClearBetweenRaces();
        deltaReferenceSelected = false;
        deltaReference = null; deltaTrackId = null; deltaCurve = null; deltaCurveId = null;
        deltaPreviousTime = null; deltaPreviousProgress = null; deltaDiscontinuous = false;
        FinishUnmatchedCapture(false);
        recordedSessionTrackId = null;
        Volatile.Write(ref currentCompetitionSnapshot, null);
        captureArmed = false;
        captureStartConfirmed = false;
        captureEligibleForPointToPointFinish = false;
        capture.Clear();
        lifecycle.ResetSession();
        heldComparisons = null;
        ClearCumulativeHistoricalDeltaDisplay();
        trackMatchEverPlausible = false;
        currentTrackGeometryPlausible = true;
        ResetAutomaticMatchState();
    }

    private void EndCompetitionSession()
    {
        var completedSnapshot = Volatile.Read(ref currentCompetitionSnapshot);
        if (completedSnapshot is not null)
        {
            Volatile.Write(ref recentCompetition, new RecentCompetitionState(
                completedSnapshot,
                DateTimeOffset.UtcNow + RecentCompetitionRetention));
        }
        else
        {
            ClearRecentCompetition();
        }

        ResetCompetitionSession();
        competitionActive = false;
    }

    private LapRecord? TryCompletePendingLapAtCompetitionEnd()
    {
        if (lastCompetitionFrame is not { } frame ||
            !IsPendingRouteCompleteAtFinish(frame.Raw.Position, frame.Raw.CurrentLap, false)) return null;
        var historicalReference = EnsureDeltaReference(frame);
        var completedLap = CompleteLap(frame);
        if (completedLap is null) return null;
        lapArmed = false;
        heldComparisons = BuildCompletedComparisons(completedLap);
        heldCumulativeHistoricalDeltaSeconds = CompletedLapDelta(completedLap, historicalReference);
        heldCumulativeHistoricalDeltaUntil = heldCumulativeHistoricalDeltaSeconds is null
            ? DateTimeOffset.MinValue
            : frame.ArrivalTime + LapHudDisplayTiming.CumulativeHistoricalDeltaDuration;
        holdComparisonsUntil = frame.ArrivalTime + CompletedLapHoldDuration();
        return completedLap;
    }

    private bool TryCompletePendingRouteLearningAtCompetitionEnd()
    {
        if (track is not null || !captureArmed || capture.Count < 40 || lastCompetitionFrame is not { } frame)
            return false;

        var lastLapChanged = frame.Raw.LastLap > 0 &&
                             Math.Abs(frame.Raw.LastLap - lastLapValueAtLapStart) > 0.0005f;
        var layout = TrackAlgorithms.InferLayout(capture);
        var capturedLength = CapturedRouteLength();
        var elapsed = Math.Max(frame.Raw.LastLap, Math.Max(frame.Raw.CurrentLap, frame.Raw.CurrentRaceTime));
        var constrainedPointToPointFallback = layout == TrackLayoutKind.PointToPoint &&
                                              captureEligibleForPointToPointFinish &&
                                              capturedLength >= 300 &&
                                              elapsed >= 10;
        LogIfInitialized(
            $"Route learning exit assessment: points={capture.Count}, length={capturedLength:0.0}m, layout={layout}, " +
            $"eligible={captureEligibleForPointToPointFinish}, current={frame.Raw.CurrentLap:0.000}, " +
            $"last={frame.Raw.LastLap:0.000}, race={frame.Raw.CurrentRaceTime:0.000}, lastLapChanged={lastLapChanged}, " +
            $"openRouteFallback={constrainedPointToPointFallback}.");

        if (!captureEligibleForPointToPointFinish || elapsed < 10) return false;
        if (!lastLapChanged && !constrainedPointToPointFallback) return false;

        if (!CompleteTemplate(frame.Source, layout)) return false;
        lapArmed = false;
        return true;
    }

    private double CapturedRouteLength()
    {
        var length = 0d;
        for (var index = 1; index < capture.Count; index++)
            length += Math.Sqrt(capture[index].DistanceSquaredTo(capture[index - 1]));
        return length;
    }

    private bool IsPendingRouteCompleteAtFinish(Vector3F position, float currentLapTime, bool officialCompletionSignal, float officialSeconds = 0)
    {
        if (track is null || !lapArmed || sectors.Count == 0 || currentSamples.Count < 20) return false;
        if (!officialCompletionSignal && lastRewindLapTime is float rewindTime && currentLapTime < rewindTime + 1)
            return false;
        var sampledTotal = currentSamples.Max(sample => sample.ElapsedSeconds);
        if (sampledTotal < 10) return false;

        var projectionRatio = validProjectionSamples / (double)Math.Max(1, validProjectionSamples + invalidProjectionSamples);
        if (projectionRatio < 0.90) return false;

        var endTolerance = Math.Max(8, Math.Min(30, track.MatchingToleranceMeters * 1.5));
        if (currentSamples.Max(sample => sample.S) < track.LengthMeters - endTolerance) return false;

        var finish = track.LayoutKind == TrackLayoutKind.PointToPoint ? track.Points[^1] : track.Points[0];
        bool IsAtFinish(double x, double y, double z)
        {
            var dx = finish.X - x;
            var dy = finish.Y - y;
            var dz = finish.Z - z;
            return dx * dx + dy * dy + dz * dz <= endTolerance * endTolerance;
        }
        if (!IsAtFinish(position.X, position.Y, position.Z))
        {
            // A sprint result can arrive after the car has coasted beyond the recorded line.
            // Require an actual sample at the finish at the time reported by the game.
            if (!officialCompletionSignal || track.LayoutKind != TrackLayoutKind.PointToPoint ||
                !currentSamples.Any(sample => sample.S >= track.LengthMeters - endTolerance &&
                    Math.Abs(sample.ElapsedSeconds - officialSeconds) <= 1 &&
                    IsAtFinish(sample.X, sample.Y, sample.Z))) return false;
        }

        return Enumerable.Range(0, sectors.Count).All(index => EstimateSectorTime(index) is > 0);
    }

    private RecentCompetitionState? GetRecentCompetition()
    {
        var recent = Volatile.Read(ref recentCompetition);
        return recent is not null && DateTimeOffset.UtcNow < recent.ExpiresAt ? recent : null;
    }

    private void ClearRecentCompetition() => Volatile.Write(ref recentCompetition, null);

    private void PublishCompetitionState(LapHudState state)
    {
        var matchRejectionEligible = unmatchedCapture is null && track?.IsRecordOnly != true && !forceTrackLearning &&
                                     compatibleTracks.Count > 0 &&
                                     (automaticMatchRejected ||
                                      !trackMatchEverPlausible && !currentTrackGeometryPlausible);
        if (matchRejectionEligible &&
            !string.Equals(state.TrackName, AutomaticMatchRejectedTrackName, StringComparison.Ordinal))
        {
            state = state with
            {
                Phase = TrackLearningPhase.MatchingTrack,
                Status = AutomaticMatchRejectedStatus,
                Instruction = AutomaticMatchRejectedInstruction,
                MatchState = TrackMatchState.Unknown,
                MatchConfidence = 0,
                TrackName = AutomaticMatchRejectedTrackName
            };
        }

        LapSummary? previousSessionLap = null;
        lock (lapGate)
        {
            foreach (var candidate in visibleLaps)
                if (candidate.SessionId == sessionId &&
                    (previousSessionLap is null || candidate.StartedAt > previousSessionLap.StartedAt))
                    previousSessionLap = candidate;
        }
        state = state with
        {
            CompetitionSessionId = sessionId,
            CurrentLapSeconds = Math.Max(0, lastCompetitionFrame?.Raw.CurrentLap ?? state.CurrentLapSeconds),
            CurrentLapNumber = lastCompetitionFrame is { } timingFrame ? timingFrame.Raw.LapNumber + 1 : null,
            HasLapTime = state.Phase != TrackLearningPhase.WaitingForStartLine,
            PreviousLapSeconds = previousSessionLap?.TotalSeconds,
            PreviousLapValid = previousSessionLap?.IsValid ?? true,
            ReferenceLapSeconds = deltaReference?.TotalSeconds,
            IsCurrentLapInvalidated = currentLapInvalidated,
            IsPointToPoint = automaticMatchLocked && track?.LayoutKind == TrackLayoutKind.PointToPoint,
            MatchRejectionEligible = matchRejectionEligible
        };
        Volatile.Write(ref currentCompetitionSnapshot, state);
        Volatile.Write(ref snapshot, state);
    }

    private void BeginCompetitionSession(TelemetryFrame frame)
    {
        var raw = frame.Raw;
        if (lastInferredCompetitionEndAt is DateTimeOffset inferredEndAt &&
            frame.ArrivalTime - inferredEndAt <= TimeSpan.FromSeconds(15) &&
            raw.CurrentRaceTime >= lastInferredCompetitionRaceTime - 0.5f)
        {
            RecordDiagnostic(
                "race.false-end-recovered",
                "比赛计时仍在延续，上一条结束判定可能不正确。",
                true,
                frame.ArrivalTime,
                new Dictionary<string, string>
                {
                    ["endedRaceTime"] = lastInferredCompetitionRaceTime.ToString("0.000"),
                    ["resumedRaceTime"] = raw.CurrentRaceTime.ToString("0.000"),
                    ["resumeDelaySeconds"] =
                        (frame.ArrivalTime - inferredEndAt).TotalSeconds.ToString("0.000")
                });
        }
        lastInferredCompetitionEndAt = null;
        ResetAutomaticMatchState();
        ClearRecentCompetition();
        lifecycle.BeginCompetition(raw, track is null);
        if (!forceTrackLearning) manualEnrollment = null;
        BeginCompetitionEvidence(frame);
        captureArmed = false;
        captureStartConfirmed = false;
        captureEligibleForPointToPointFinish = track is null &&
                                                raw.CurrentRaceTime <= 5 &&
                                                raw.CurrentLap <= 5;
        capture.Clear();
        heldComparisons = null;
        ClearCumulativeHistoricalDeltaDisplay();
        trackMatchEverPlausible = false;
        currentTrackGeometryPlausible = track is null;
    }

    private void ResetAutomaticMatchState()
    {
        fineCandidateCursor = 0;
        fineSweepCandidates = [];
        fineSweepSample = null;
        automaticMatch.Reset();
        automaticMatchCandidates.Clear();
        automaticMatchCoarseEliminated.Clear();
        Volatile.Write(ref trackMatchDiagnostics, new TrackMatchDiagnostics(
            DateTimeOffset.MinValue,
            "等待比赛或起点",
            compatibleTracks.Count,
            0,
            0,
            [],
            []));
        ResetSevereDeviationEvidence();
    }

    private bool ShouldBeginNewCompetitionSession(TelemetryFrame frame)
    {
        var raw = frame.Raw;
        var raceClockRestarted = previousCurrentRaceTime is > 15 &&
                                 raw.CurrentRaceTime + 5 < previousCurrentRaceTime.Value;
        var returnedToOpeningLap = raw.LapNumber <= 1 && raw.CurrentLap <= 5 && raw.CurrentRaceTime <= 15;
        var previousResultsCleared = raw.LastLap <= 0 && raw.BestLap <= 0;
        if (!raceClockRestarted || !returnedToOpeningLap || !previousResultsCleared ||
            lastCompetitionFrame is not { } previous) return false;

        // A wrong or unidentified route cannot supply finish evidence. A low-speed opening
        // at another known grid can: require relocation from both the last active position
        // and this session's opening, so rewinding to our own grid does not reset the session.
        var launching = raw.CurrentRaceTime is >= 0 and <= 1 && raw.CurrentLap is >= 0 and <= 1 && raw.Speed is >= 0 and <= 5;
        var slowGridStart = launching && compatibleTracks.Any(candidate => candidate.IsOnStartingGrid(raw.Position));
        if (slowGridStart && lifecycle.OpeningPosition is { } opening &&
            DistanceMeters(opening, raw.Position) > 250 && DistanceMeters(previous.Raw.Position, raw.Position) > 250)
            return true;
        var interrupted = competitionSignalSuspended || frame.ArrivalTime - previous.ArrivalTime >= TimeSpan.FromSeconds(2);
        if (!interrupted)
        {
            if (!slowGridStart || track is null || trackSpatialIndex is null) return false;
            var oldRoute = trackSpatialIndex.ProjectNearest(raw.Position.X, raw.Position.Y, raw.Position.Z, track.MatchingToleranceMeters);
            if (IsProjectionValid(track, oldRoute)) return false;
        }

        // A lap saved earlier in this session does not establish that the player just
        // finished. Rewinding through a menu can clear LastLap and both clocks as well.
        var terminalResult = !lapArmed && previous.Raw.LastLap > 0;
        var justCrossed = previous.Raw.LastLap > 0 && previous.Raw.CurrentLap <= 1 &&
                          previous.ArrivalTime - lastCrossingAt <= TimeSpan.FromSeconds(1);
        if (terminalResult || justCrossed && launching)
        {
            lock (lapGate)
            {
                if (visibleLaps.Any(lap => lap.SessionId == sessionId)) return true;
            }
        }
        return (competitionSignalSuspended || slowGridStart) &&
               IsPendingRouteCompleteAtFinish(previous.Raw.Position, previous.Raw.CurrentLap, false);
    }

    private static double DistanceMeters(Vector3F first, Vector3F second)
    {
        var dx = (double)first.X - second.X;
        var dy = (double)first.Y - second.Y;
        var dz = (double)first.Z - second.Z;
        return Math.Sqrt(dx * dx + dy * dy + dz * dz);
    }

    private IReadOnlyList<SectorComparison> BuildCompletedComparisons(LapRecord lap)
    {
        var comparisons = new List<SectorComparison>(sectors.Count);
        for (var index = 0; index < sectors.Count; index++)
        {
            var segment = lap.Segments.FirstOrDefault(candidate => candidate.Index == index);
            var current = segment is { IsValid: true, TimeSeconds: > 0 } ? segment.TimeSeconds : (double?)null;
            var (sessionBest, allTimeBest) = BestVisibleSectorTimes(index, lap.Vehicle.CarClass);
            var pointToPoint = track?.LayoutKind == TrackLayoutKind.PointToPoint;
            var state = SectorColorClassifier.Classify(
                current,
                current is not null,
                sessionBest,
                allTimeBest,
                considerCurrentSessionBest: !pointToPoint);
            var reference = pointToPoint ? allTimeBest : sessionBest ?? allTimeBest;
            comparisons.Add(new SectorComparison(index, current, sessionBest, allTimeBest,
                current is not null && reference is not null ? current - reference : null,
                state, false));
        }

        return comparisons;
    }

    private (double? SessionBest, double? AllTimeBest) BestVisibleSectorTimes(int index, int performanceClass)
    {
        if (track is null) return (null, null);
        LapSummary[] snapshotLaps;
        lock (lapGate) snapshotLaps = visibleLaps.ToArray();
        var comparable = snapshotLaps
            .Where(lap => lap.IsValid && lap.TrackId == track.Id && lap.Direction == track.Direction &&
                          lap.SectorSchemaVersion == TrackAlgorithms.SectorSchemaVersion &&
                          lap.Vehicle.CarClass == performanceClass)
            .ToArray();
        double? Best(IEnumerable<LapSummary> laps) => laps
            .SelectMany(lap => lap.Segments)
            .Where(segment => segment.Index == index && segment.IsValid && segment.TimeSeconds > 0)
            .Select(segment => (double?)segment.TimeSeconds)
            .Min();
        return (Best(comparable.Where(lap => lap.SessionId == sessionId)), Best(comparable));
    }

    private double? CurrentCumulativeHistoricalDelta(int currentSector)
    {
        if (currentSector <= 0 || currentSector >= sectorStartTimes.Length) return null;
        var currentCumulative = sectorStartTimes[currentSector] - sectorStartTimes[0];
        if (currentCumulative <= 0) return null;
        var historical = deltaReference;
        if (historical is null) return null;

        var referenceCumulative = 0d;
        for (var index = 0; index < currentSector; index++)
        {
            var segment = historical.Segments.FirstOrDefault(candidate => candidate.Index == index);
            if (segment is not { IsValid: true, TimeSeconds: > 0 }) return null;
            referenceCumulative += segment.TimeSeconds;
        }

        return currentCumulative - referenceCumulative;
    }

    private static double? CompletedLapDelta(LapRecord completedLap, LapSummary? historicalReference) =>
        historicalReference is null ? null : completedLap.TotalSeconds - historicalReference.TotalSeconds;

    private void UpdateSectorProgress(int currentSector, double currentLapSeconds, bool rewound)
    {
        if (sectorStartTimes.Length == 0) return;
        currentSector = Math.Clamp(currentSector, 0, sectorStartTimes.Length - 1);
        if (rewound)
        {
            for (var index = currentSector + 1; index < sectorStartTimes.Length; index++) sectorStartTimes[index] = 0;
            for (var index = currentSector; index < completedSectorTimes.Length; index++) completedSectorTimes[index] = null;
            observedSectorIndex = currentSector;
            return;
        }

        if (currentSector <= observedSectorIndex) return;
        for (var index = observedSectorIndex + 1; index <= currentSector; index++)
        {
            completedSectorTimes[index - 1] = EstimateSectorTimeFromSamples(index - 1);
            sectorStartTimes[index] = currentLapSeconds;
        }
        observedSectorIndex = currentSector;
    }

    private void UpdateTrackMatchPlausibility(Vector3F position)
    {
        if (track is null || track.Points.Count == 0)
        {
            currentTrackGeometryPlausible = true;
            return;
        }

        // A confirmed route is invalidated only by sustained high-distance
        // evidence. A single wide corner, rewind frame, or packet gap must not
        // flash the no-match state.
        if (automaticMatchLocked)
        {
            currentTrackGeometryPlausible = true;
            trackMatchEverPlausible = true;
            return;
        }

        var maximumDistance = SevereDeviationDistanceMeters(track);
        var projection = trackSpatialIndex?.ProjectNearest(
            position.X,
            position.Y,
            position.Z,
            maximumDistance);
        currentTrackGeometryPlausible = projection is { IsValid: true, DistanceMeters: var distance } &&
                                        distance <= maximumDistance;
        if (currentTrackGeometryPlausible) trackMatchEverPlausible = true;
    }

    private TimeSpan CompletedLapHoldDuration() =>
        LapHudDisplayTiming.CompletedLapHoldDuration(getOverlayLayout());

    private void ReloadVisibleLaps()
    {
        var loaded = track is null ? [] : store.LoadLapHistory(track.Id);
        lock (lapGate)
        {
            visibleLaps.Clear();
            visibleLaps.AddRange(loaded);
            visibleLapDetails.Clear();
        }
    }

    private int VisibleLapCount
    {
        get { lock (lapGate) return visibleLaps.Count; }
    }

    private static IReadOnlyList<LapSample> DownsampleForStorage(IReadOnlyList<LapSample> samples)
    {
        if (samples.Count <= 2) return samples.ToArray();

        const double minimumIntervalSeconds = 0.1;
        var downsampled = new List<LapSample>(Math.Min(samples.Count, 800)) { samples[0] };
        var lastAddedIndex = 0;
        var nextElapsed = samples[0].ElapsedSeconds + minimumIntervalSeconds;
        for (var index = 1; index < samples.Count - 1; index++)
        {
            if (samples[index].ElapsedSeconds + 0.000001 < nextElapsed) continue;
            downsampled.Add(samples[index]);
            lastAddedIndex = index;
            nextElapsed = samples[index].ElapsedSeconds + minimumIntervalSeconds;
        }

        if (lastAddedIndex != samples.Count - 1) downsampled.Add(samples[^1]);
        return downsampled;
    }

    private void RegisterVisibleLap(LapRecord lap)
    {
        lock (lapGate)
        {
            RememberSummaryReference(lap);
            visibleLaps.RemoveAll(candidate => candidate.Id == lap.Id);
            visibleLaps.Add(LapSummary.FromRecord(lap));
            visibleLapDetails[lap.Id] = lap;
            TrimVisibleLapDetails();
            visibleLaps.Sort((left, right) => left.StartedAt.CompareTo(right.StartedAt));
            var keep = LazyForzaStore.SelectRetainedLapIds(visibleLaps, store.LapCapacity);
            visibleLaps.RemoveAll(candidate => !keep.Contains(candidate.Id));
            foreach (var lapId in visibleLapDetails.Keys.Where(id => !keep.Contains(id)).ToArray())
                visibleLapDetails.Remove(lapId);
        }
    }

    private void TrimVisibleLapDetails()
    {
        const int maximumCachedLaps = 8;
        if (visibleLapDetails.Count <= maximumCachedLaps) return;
        foreach (var lapId in visibleLapDetails.Values
                     .OrderByDescending(lap => lap.StartedAt)
                     .Skip(maximumCachedLaps)
                     .Select(lap => lap.Id)
                     .ToArray())
            visibleLapDetails.Remove(lapId);
    }

    private void QueuePersistence(LapPersistenceCommand command) => persistence.Enqueue(command);

    private bool IsCompatible(TrackTemplate candidate, IReadOnlyList<SectorDefinition> candidateSectors) =>
        candidate.WorldId == store.DrivingWorldId && (expectedTrackSource is null || candidate.Source == expectedTrackSource) &&
        !candidate.IsRecordOnly &&
        candidate.TimingKind == TrackTimingKind.GameEvent &&
        HasCompatibleSectors(candidateSectors);

    private bool IsAnalysisCompatible(TrackTemplate candidate, IReadOnlyList<SectorDefinition> candidateSectors) =>
        candidate.WorldId == store.DrivingWorldId && (expectedTrackSource is null || candidate.Source == expectedTrackSource) &&
        HasCompatibleSectors(candidateSectors);

    private static bool HasCompatibleSectors(IReadOnlyList<SectorDefinition> candidateSectors) =>
        candidateSectors.Count > 0 &&
        candidateSectors.All(sector =>
            sector.SectorSchemaVersion == TrackAlgorithms.SectorSchemaVersion &&
            sector.AlgorithmVersion == TrackAlgorithms.SectorAlgorithmVersion);

    private void RecoverFromRewind(TelemetryFrame frame)
    {
        if (track is null) return;
        heldComparisons = null;
        ClearCumulativeHistoricalDeltaDisplay();

        var stayedInLap = previousLapNumber == frame.Raw.LapNumber;
        if (stayedInLap)
        {
            currentSamples.RemoveAll(sample => sample.ElapsedSeconds >= frame.Raw.CurrentLap);
            validProjectionSamples = currentSamples.Count;
            lifecycle.InvalidProjectionTimes.RemoveAll(time => time >= frame.Raw.CurrentLap);
            lastRewindLapTime = frame.Raw.CurrentLap;
        }
        else
        {
            BeginLap(frame.Raw.CurrentLap, frame.Raw.LastLap, frame.ArrivalTime);
            lapArmed = true;
            currentLapInvalidated = true;
        }

        var projection = TrackAlgorithms.ProjectConstrained(
            track.Points,
            frame.Raw.Position.X,
            frame.Raw.Position.Y,
            frame.Raw.Position.Z,
            track.Points.Count / 2,
            track.Points.Count,
            track.Points.Count);
        if (projection.IsValid)
        {
            projectionIndex = projection.SegmentIndex;
            lastS = projection.S;
        }

        confidentProjectionCount = Math.Min(10, currentSamples.Count);
        deltaDiscontinuous = true;
    }

    private void UpdatePrevious(Fh6RawTelemetry raw)
        => lifecycle.UpdatePrevious(raw);

    private bool IsStartLineGeometryPlausible(Vector3F position)
    {
        if (track is null) return true;
        var start = track.Points[0];
        var dx = start.X - position.X;
        var dy = start.Y - position.Y;
        var dz = start.Z - position.Z;
        var maximumDistance = Math.Max(20, track.MatchingToleranceMeters * 2);
        return dx * dx + dy * dy + dz * dz <= maximumDistance * maximumDistance &&
               (waitingForInitialStartLine || lastS >= track.LengthMeters * 0.75);
    }

    private CompletedLapTimeResolution ResolveCompletedLapTime(Fh6RawTelemetry raw, double sampledTotal)
    {
        var tolerance = Math.Max(2, sampledTotal * 0.05);
        var lastLapChanged = Math.Abs(raw.LastLap - lastLapValueAtLapStart) > 0.0005f;
        if (raw.LastLap > 0 && lastLapChanged && Math.Abs(raw.LastLap - sampledTotal) <= tolerance)
            return new CompletedLapTimeResolution(raw.LastLap, "LastLap");

        // The final route point can fall just beyond the projection tolerance. In that
        // case the last stored sample is one telemetry frame early, while CurrentLap
        // still carries the official event timer at the finish.
        if (raw.CurrentLap >= 10 && Math.Abs(raw.CurrentLap - sampledTotal) <= tolerance)
            return new CompletedLapTimeResolution(raw.CurrentLap, "CurrentLap");

        if (previousCurrentLap is float previousLapTime && previousCurrentRaceTime is float previousRaceTime &&
            raw.CurrentLap < previousLapTime && raw.CurrentRaceTime >= previousRaceTime)
        {
            var interpolated = previousLapTime + raw.CurrentRaceTime - previousRaceTime;
            if (interpolated > 0 && Math.Abs(interpolated - sampledTotal) <= tolerance)
                return new CompletedLapTimeResolution(interpolated, "RaceTimeInterpolation");
        }

        return new CompletedLapTimeResolution(sampledTotal, "SampledFallback");
    }

    private readonly record struct CompletedLapTimeResolution(double Seconds, string Source);

    private void RecordDiagnostic(
        string code,
        string summary,
        bool isAnomaly,
        DateTimeOffset occurredAt,
        IReadOnlyDictionary<string, string>? data = null) =>
        diagnosticSink?.Invoke(new DiagnosticSignal(code, summary, isAnomaly, occurredAt, data));

    private double? EstimateSectorTime(int index)
    {
        if (index >= 0 && index < completedSectorTimes.Length && index < observedSectorIndex)
            return completedSectorTimes[index];
        return EstimateSectorTimeFromSamples(index);
    }

    private double? EstimateSectorTimeFromSamples(int index)
    {
        var samples = currentSamples.Where(sample => sample.S >= sectors[index].StartS && sample.S <= sectors[index].EndS).ToArray();
        if (samples.Length < 2) return null;
        var sectorLength = sectors[index].EndS - sectors[index].StartS;
        var edgeTolerance = Math.Min(25, Math.Max(5, sectorLength * 0.15));
        if (samples[0].S > sectors[index].StartS + edgeTolerance ||
            samples[^1].S < sectors[index].EndS - edgeTolerance)
        {
            return null;
        }

        var duration = samples[^1].ElapsedSeconds - samples[0].ElapsedSeconds;
        return duration > 0 ? duration : null;
    }

    private void ResetLiveCumulativeHistoricalDelta()
    {
        liveCumulativeHistoricalDeltaSeconds = null;
        liveCumulativeHistoricalDeltaUntil = DateTimeOffset.MinValue;
        liveCumulativeHistoricalDeltaSector = -1;
    }

    private void ClearCumulativeHistoricalDeltaDisplay()
    {
        heldCumulativeHistoricalDeltaSeconds = null;
        heldCumulativeHistoricalDeltaUntil = DateTimeOffset.MinValue;
        ResetLiveCumulativeHistoricalDelta();
    }

    private sealed class CompatibleTrack
    {
        private readonly TrackSpatialIndex startSpatialIndex;

        public CompatibleTrack(
            TrackTemplate track,
            IReadOnlyList<SectorDefinition> sectors)
        {
            Track = track;
            Sectors = sectors;
            MatchingRoute = track.LayoutKind == TrackLayoutKind.Circuit
                ? BuildWrappedCircuit(track)
                : track.Points;
            RouteSpatialIndex = new TrackSpatialIndex(track.Points);
            startSpatialIndex = new TrackSpatialIndex(
                track.Points,
                includedSegmentIndices: StartSegmentIndices(track));
        }

        public TrackTemplate Track { get; private set; }
        public void Rename(string name)
        {
            if (Track.Name != name) Track = Track with { Name = name };
        }
        public IReadOnlyList<SectorDefinition> Sectors { get; }
        public IReadOnlyList<TrackPoint> MatchingRoute { get; }
        public TrackSpatialIndex RouteSpatialIndex { get; }

        public bool IsStartEligible(Vector3F position, bool allowMidRouteStart)
        {
            var projection = InitialProjection(position, allowMidRouteStart);
            return projection.IsValid &&
                   (projection.DistanceMeters <= AutomaticMatchCandidate.InitialGateMeters(Track) ||
                    !allowMidRouteStart && IsOnStartingGrid(position));
        }

        public bool IsOnStartingGrid(Vector3F position)
        {
            if (Track.Points.Count < 2) return false;
            var start = Track.Points[0];
            var dx = position.X - start.X;
            var dz = position.Z - start.Z;
            var along = dx * start.TangentX + dz * start.TangentZ;
            var across = dx * start.TangentZ - dz * start.TangentX;
            // Rear rows can precede a point-to-point recording by over 100 m.
            // Extend only the grid along its heading; fine route/elevation checks stay unchanged.
            return along is >= -200 and <= 80 &&
                   Math.Abs(across) <= 80 && Math.Abs(position.Y - start.Y) <= 15;
        }

        public ProjectionResult InitialProjection(Vector3F position, bool allowMidRouteStart)
        {
            var radius = AutomaticMatchCandidate.InitialGateMeters(Track);
            if (!allowMidRouteStart && IsOnStartingGrid(position)) radius = Math.Max(radius, 220);
            var index = allowMidRouteStart ? RouteSpatialIndex : startSpatialIndex;
            return index.ProjectNearest(position.X, position.Y, position.Z, radius);
        }

        private static IEnumerable<int> StartSegmentIndices(TrackTemplate track)
        {
            if (track.Points.Count < 2) return [];
            var windowMeters = Math.Clamp(track.LengthMeters * 0.12, 200, 450);
            var indices = new HashSet<int>();
            for (var index = 0; index < track.Points.Count - 1; index++)
            {
                if (track.Points[index].S <= windowMeters) indices.Add(index);
            }
            if (track.LayoutKind == TrackLayoutKind.Circuit)
            {
                var suffixBoundary = Math.Max(0, track.LengthMeters - windowMeters);
                for (var index = 0; index < track.Points.Count - 1; index++)
                {
                    if (track.Points[index + 1].S >= suffixBoundary) indices.Add(index);
                }
            }
            return indices;
        }

        private static IReadOnlyList<TrackPoint> BuildWrappedCircuit(TrackTemplate track)
        {
            var points = new List<TrackPoint>(track.Points.Count * 2 - 1);
            points.AddRange(track.Points);
            points.AddRange(track.Points
                .Skip(1)
                .Select(point => point with { S = point.S + track.LengthMeters }));
            return points;
        }
    }

    private sealed class AutomaticMatchCandidate
    {
        private readonly IReadOnlyList<TrackPoint> matchingRoute;
        private readonly bool allowMidRouteStart;
        private Vector3F initialPosition;
        private RouteFeature expectedEarlyFeature;
        private double initialS;
        private double startTangentX;
        private double startTangentZ;
        private double distanceTotal;
        private Vector3F lastObservedPosition;
        private Vector3F lastFeaturePosition;
        private double observedTravelMeters;
        private double lastValidTravelMeters;
        private double observedSignedTurn;
        private double observedAbsoluteTurn;
        private double? previousObservedHeading;
        private double directionPenalty;
        private double curvaturePenalty;
        private bool directionEvaluated;
        private bool curvatureEvaluated;
        private bool routeAcquired;

        public AutomaticMatchCandidate(
            CompatibleTrack saved,
            bool allowMidRouteStart,
            Fh6RawTelemetry initialFrame)
        {
            Saved = saved;
            matchingRoute = saved.MatchingRoute;
            this.allowMidRouteStart = allowMidRouteStart;
            initialPosition = initialFrame.Position;
            lastObservedPosition = initialFrame.Position;
            lastFeaturePosition = initialFrame.Position;
            var initialProjection = saved.InitialProjection(initialFrame.Position, allowMidRouteStart);
            StartDistanceMeters = initialProjection.IsValid
                ? initialProjection.DistanceMeters
                : double.PositiveInfinity;
            StartEligible = initialProjection.IsValid &&
                            (initialProjection.DistanceMeters <= InitialGateMeters(saved.Track) ||
                             !allowMidRouteStart && saved.IsOnStartingGrid(initialFrame.Position));
            if (!StartEligible)
            {
                EliminationReason = initialProjection.IsValid
                    ? $"起点距离 {initialProjection.DistanceMeters:0.0} m 超出 {InitialGateMeters(saved.Track):0} m"
                    : "起点区域空间索引无相邻路线";
                return;
            }

            ProjectionIndex = initialProjection.SegmentIndex;
            initialS = initialProjection.S;
            var tangent = SegmentDirection(matchingRoute, ProjectionIndex);
            startTangentX = tangent.X;
            startTangentZ = tangent.Z;
            expectedEarlyFeature = CalculateRouteFeature(matchingRoute, ProjectionIndex, 120);
        }

        public CompatibleTrack Saved { get; }
        public bool StartEligible { get; }
        public bool IsEliminated => !StartEligible || EliminationReason is not null;
        public bool IsFineCandidate { get; set; }
        public bool RouteAcquired => routeAcquired;
        public bool LastProjectionValid { get; private set; }
        public bool HasLostRoute => observedTravelMeters - lastValidTravelMeters >= Math.Max(80, EffectiveToleranceMeters * 2);
        public string? EliminationReason { get; private set; }
        public double StartDistanceMeters { get; }
        public int Observations { get; private set; }
        public int ValidObservations { get; private set; }
        public int ProjectionIndex { get; private set; }
        public double ProgressMeters { get; private set; }
        public double RequiredProgressMeters => Math.Clamp(
            Saved.Track.LengthMeters * 0.12,
            AutomaticMatchMinimumProgressMeters,
            AutomaticMatchMaximumProgressMeters);
        public double MeanDistanceMeters => ValidObservations == 0
            ? double.PositiveInfinity
            : distanceTotal / ValidObservations;
        public double ValidRatio => ValidObservations / (double)Math.Max(1, Observations);
        public double Quality => MeanDistanceMeters + ((1 - ValidRatio) * 80);
        public double CoarseQuality => StartDistanceMeters + directionPenalty + curvaturePenalty;
        public double EffectiveToleranceMeters => FineToleranceMeters(Saved.Track);

        public void ObserveCoarse(Vector3F position)
        {
            if (IsEliminated) return;
            if (!routeAcquired)
            {
                lastObservedPosition = position;
                lastFeaturePosition = position;
                return;
            }
            UpdateCoarseGeometry(position);
        }

        public void ObserveProjection(Fh6RawTelemetry raw)
        {
            if (IsEliminated || !IsFineCandidate) return;
            var projection = routeAcquired
                ? TrackAlgorithms.ProjectConstrained(
                    matchingRoute,
                    raw.Position.X,
                    raw.Position.Y,
                    raw.Position.Z,
                    ProjectionIndex,
                    searchBehind: 8,
                    searchAhead: 96)
                : Saved.InitialProjection(raw.Position, allowMidRouteStart);
            var valid = IsFineProjectionValid(projection);
            LastProjectionValid = valid;
            if (!routeAcquired)
            {
                if (!valid) return;
                AcquireRoute(projection, raw.Position);
            }

            Observations++;
            if (!valid)
            {
                if (Observations >= 16 && ValidRatio < 0.25)
                    EliminationReason = $"连续三维投影不匹配（有效率 {ValidRatio:P0}）";
                return;
            }

            lastValidTravelMeters = observedTravelMeters;
            ProjectionIndex = projection.SegmentIndex;
            ProgressMeters = Math.Max(ProgressMeters, projection.S - initialS);
            ValidObservations++;
            distanceTotal += projection.DistanceMeters;

            var lengthLimit = Math.Min(
                AutomaticMatchMaximumTravelMeters,
                Math.Max(300, Saved.Track.LengthMeters * 1.15));
            if (observedTravelMeters >= lengthLimit &&
                ProgressMeters < Math.Min(RequiredProgressMeters, observedTravelMeters * 0.35))
            {
                EliminationReason =
                    $"长度/进度范围不兼容（行驶 {observedTravelMeters:0} m，路线进度 {ProgressMeters:0} m）";
            }
        }

        private bool IsFineProjectionValid(ProjectionResult projection) =>
            projection.IsValid &&
            projection.DistanceMeters <= FineToleranceMeters(Saved.Track) &&
            projection.ElevationErrorMeters <= ElevationToleranceMeters(Saved.Track);

        private void AcquireRoute(ProjectionResult projection, Vector3F position)
        {
            routeAcquired = true;
            ProjectionIndex = projection.SegmentIndex;
            initialS = projection.S;
            initialPosition = position;
            lastObservedPosition = position;
            lastFeaturePosition = position;
            observedTravelMeters = 0;
            observedSignedTurn = 0;
            observedAbsoluteTurn = 0;
            previousObservedHeading = null;
            directionPenalty = 0;
            curvaturePenalty = 0;
            directionEvaluated = false;
            curvatureEvaluated = false;
            var tangent = SegmentDirection(matchingRoute, ProjectionIndex);
            startTangentX = tangent.X;
            startTangentZ = tangent.Z;
            expectedEarlyFeature = CalculateRouteFeature(matchingRoute, ProjectionIndex, 120);
        }

        public double Confidence(AutomaticMatchCandidate? runnerUp)
        {
            var tolerance = Math.Max(1, FineToleranceMeters(Saved.Track));
            var distanceConfidence = Math.Clamp(1 - (MeanDistanceMeters / tolerance), 0, 1);
            var progressConfidence = Math.Clamp(ProgressMeters / RequiredProgressMeters, 0, 1);
            var separationConfidence = runnerUp is null
                ? 1
                : Math.Clamp((runnerUp.Quality - Quality) / 12, 0, 1);
            return Math.Clamp(
                (ValidRatio * 0.45) +
                (distanceConfidence * 0.25) +
                (progressConfidence * 0.15) +
                (separationConfidence * 0.15),
                0,
                1);
        }

        public bool SharesStartWith(AutomaticMatchCandidate other)
        {
            var first = matchingRoute[Math.Clamp(ProjectionIndex, 0, matchingRoute.Count - 1)];
            var second = other.matchingRoute[Math.Clamp(other.ProjectionIndex, 0, other.matchingRoute.Count - 1)];
            var dx = first.X - second.X;
            var dy = first.Y - second.Y;
            var dz = first.Z - second.Z;
            var startDistance = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
            var directionDot = (startTangentX * other.startTangentX) +
                               (startTangentZ * other.startTangentZ);
            return startDistance <= 60 && directionDot >= 0.75;
        }

        public TrackMatchCandidateDiagnostic ToDiagnostic(
            string stage,
            string? eliminationReason = null) =>
            new(
                Saved.Track.Id,
                Saved.Track.Name,
                Saved.Track.LayoutKind,
                Saved.Track.Category,
                Saved.Track.LengthMeters,
                stage,
                double.IsFinite(StartDistanceMeters) ? StartDistanceMeters : null,
                double.IsFinite(MeanDistanceMeters) ? MeanDistanceMeters : null,
                ProgressMeters,
                ValidRatio,
                eliminationReason ?? EliminationReason);

        public static double InitialGateMeters(TrackTemplate track) =>
            Math.Max(80, track.MatchingToleranceMeters * 4);

        private void UpdateCoarseGeometry(Vector3F position)
        {
            var dx = position.X - lastObservedPosition.X;
            var dy = position.Y - lastObservedPosition.Y;
            var dz = position.Z - lastObservedPosition.Z;
            var movement = Math.Sqrt((dx * dx) + (dy * dy) + (dz * dz));
            if (movement is > 0.05 and < 100)
                observedTravelMeters += movement;
            lastObservedPosition = position;

            var fromStartX = position.X - initialPosition.X;
            var fromStartZ = position.Z - initialPosition.Z;
            var fromStartMagnitude = Math.Sqrt((fromStartX * fromStartX) + (fromStartZ * fromStartZ));
            if (!directionEvaluated && observedTravelMeters >= 20 && fromStartMagnitude >= 10)
            {
                directionEvaluated = true;
                var directionDot = ((fromStartX / fromStartMagnitude) * startTangentX) +
                                   ((fromStartZ / fromStartMagnitude) * startTangentZ);
                directionPenalty = (1 - Math.Clamp(directionDot, -1, 1)) * 20;
                if (directionDot < -0.2)
                {
                    EliminationReason = $"行驶方向相反（方向相似度 {directionDot:0.00}）";
                    return;
                }
            }

            var featureDx = position.X - lastFeaturePosition.X;
            var featureDz = position.Z - lastFeaturePosition.Z;
            var featureDistance = Math.Sqrt((featureDx * featureDx) + (featureDz * featureDz));
            if (featureDistance >= 4)
            {
                var heading = Math.Atan2(featureDz, featureDx);
                if (previousObservedHeading is double previousHeading)
                {
                    var turn = NormalizeAngle(heading - previousHeading);
                    observedSignedTurn += turn;
                    observedAbsoluteTurn += Math.Abs(turn);
                }
                previousObservedHeading = heading;
                lastFeaturePosition = position;
            }

            if (!curvatureEvaluated && observedTravelMeters >= 120)
            {
                curvatureEvaluated = true;
                var curvatureTolerance = Saved.Track.Category switch
                {
                    "越野" => 3.0,
                    "泥地" => 2.6,
                    _ => 2.2
                };
                var signedError = Math.Abs(observedSignedTurn - expectedEarlyFeature.SignedTurn);
                var absoluteError = Math.Abs(observedAbsoluteTurn - expectedEarlyFeature.AbsoluteTurn);
                curvaturePenalty = (signedError + absoluteError) * 5;
                if (signedError > curvatureTolerance ||
                    absoluteError > curvatureTolerance * 1.35)
                {
                    EliminationReason =
                        $"早期曲率不匹配（方向变化差 {signedError:0.00} rad，曲率差 {absoluteError:0.00} rad）";
                    return;
                }
            }

            if (Saved.Track.LayoutKind == TrackLayoutKind.PointToPoint &&
                observedTravelMeters >= 300)
            {
                var startDx = position.X - initialPosition.X;
                var startDy = position.Y - initialPosition.Y;
                var startDz = position.Z - initialPosition.Z;
                var distanceToStart = Math.Sqrt(
                    (startDx * startDx) + (startDy * startDy) + (startDz * startDz));
                if (distanceToStart <= 35)
                    EliminationReason = "观测到闭环返回起点，路线类型与定点赛不符";
            }
        }

        private static RouteFeature CalculateRouteFeature(
            IReadOnlyList<TrackPoint> route,
            int startSegment,
            double distanceLimit)
        {
            var accumulated = 0d;
            var signedTurn = 0d;
            var absoluteTurn = 0d;
            double? previousHeading = null;
            for (var index = Math.Clamp(startSegment, 0, route.Count - 2);
                 index < route.Count - 1 && accumulated < distanceLimit;
                 index++)
            {
                var start = route[index];
                var end = route[index + 1];
                var dx = end.X - start.X;
                var dz = end.Z - start.Z;
                var length = Math.Sqrt((dx * dx) + (dz * dz));
                if (length <= 0.01) continue;
                var heading = Math.Atan2(dz, dx);
                if (previousHeading is double previous)
                {
                    var turn = NormalizeAngle(heading - previous);
                    signedTurn += turn;
                    absoluteTurn += Math.Abs(turn);
                }
                previousHeading = heading;
                accumulated += length;
            }
            return new RouteFeature(signedTurn, absoluteTurn);
        }

        private static (double X, double Z) SegmentDirection(
            IReadOnlyList<TrackPoint> route,
            int segmentIndex)
        {
            var index = Math.Clamp(segmentIndex, 0, route.Count - 2);
            for (var offset = 0; offset < 8 && index + offset < route.Count - 1; offset++)
            {
                var start = route[index + offset];
                var end = route[index + offset + 1];
                var dx = end.X - start.X;
                var dz = end.Z - start.Z;
                var magnitude = Math.Sqrt((dx * dx) + (dz * dz));
                if (magnitude > 0.01) return (dx / magnitude, dz / magnitude);
            }
            return (0, 0);
        }

        private static double FineToleranceMeters(TrackTemplate track) =>
            Math.Max(
                track.MatchingToleranceMeters,
                track.Category switch
                {
                    "越野" => 55,
                    "泥地" => 35,
                    "山道" => 28,
                    _ => 22
                });

        private static double ElevationToleranceMeters(TrackTemplate track) =>
            track.Category switch
            {
                "越野" => 18,
                "泥地" => 14,
                _ => 10
            };

        private static double NormalizeAngle(double angle)
        {
            while (angle > Math.PI) angle -= Math.PI * 2;
            while (angle < -Math.PI) angle += Math.PI * 2;
            return angle;
        }

        private readonly record struct RouteFeature(double SignedTurn, double AbsoluteTurn);
    }

    private sealed record RecentCompetitionState(LapHudState Snapshot, DateTimeOffset ExpiresAt);

}
