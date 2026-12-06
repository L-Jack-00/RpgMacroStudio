using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Threading;
using System.Windows.Forms;
using OpenCvSharp;
using RpgMacroHarness.Data;
using RpgMacroHarness.Input;
using RpgMacroHarness.Vision;

namespace RpgMacroHarness.Core;

public enum TrackingOutcome
{
    Reached,
    TargetLost,
    Timeout,
    Cancelled,
    NoTargetTemplate
}

public record TargetMatchInfo(
    bool Found,
    OpenCvSharp.Point Center,
    Rect Bounds,
    double Score,
    string MatchedTemplateName,
    bool WasFlipped,
    bool IsFilteredByVerticalBand = false,
    bool IsLockedOn = false
);

public record TargetScanResult(
    TargetMatchInfo Primary,
    List<TargetMatchInfo> AllCandidates
);

public record TrackingStepDecision(
    bool IsReached,
    double DistancePx,
    int DeltaX,
    int DeltaY,
    HashSet<Keys> DesiredKeys,
    string DirectionLabel
);

public record TrackingExecutionResult(
    TrackingOutcome Outcome,
    OpenCvSharp.Point? LastPlayerPos,
    OpenCvSharp.Point? LastTargetPos,
    double LastDistancePx,
    int ElapsedMs,
    int UnstuckTriggerCount
);

/// <summary>
/// 목표 이미지와 캐릭터 기준점 간의 상대 좌표를 매 틱마다 계산하여
/// 사거리 이내에 도달할 때까지 방향키 유지 및 끼임 복구를 수행하는 폐루프 시각 추적 엔진입니다.
/// </summary>
public static class TargetTrackerEngine
{
    /// <summary>
    /// 프로필 기준점 설정을 바탕으로 현재 화면상의 캐릭터 중심 좌표(가상 화면 절대 좌표)를 산출합니다.
    /// </summary>
    public static OpenCvSharp.Point? ResolvePlayerAnchor(
        Mat screen,
        PlayerAnchorConfig? anchor,
        Dictionary<string, Mat> templateCache,
        int originX,
        int originY)
    {
        anchor ??= new PlayerAnchorConfig();

        switch (anchor.Mode)
        {
            case PlayerAnchorMode.FixedCoordinate:
                return new OpenCvSharp.Point(anchor.FixedX, anchor.FixedY);

            case PlayerAnchorMode.ImageMarker:
            {
                var tpl = GetOrLoadTemplate(
                    templateCache,
                    "anchor_marker",
                    anchor.MarkerImagePath,
                    anchor.MarkerImageBase64
                );
                if (tpl == null)
                {
                    // 마커 이미지가 비어 있으면 화면 중앙으로 안전 폴백
                    return new OpenCvSharp.Point(
                        originX + screen.Width / 2 + anchor.OffsetX,
                        originY + screen.Height / 2 + anchor.OffsetY
                    );
                }

                Rect? roi = anchor.MarkerSearchRoi != null
                    ? new Rect(
                        anchor.MarkerSearchRoi.X - originX,
                        anchor.MarkerSearchRoi.Y - originY,
                        anchor.MarkerSearchRoi.Width,
                        anchor.MarkerSearchRoi.Height)
                    : null;

                var match = ImageMatcher.Match(screen, tpl, anchor.MarkerAccuracyPercent, roi);
                if (!match.Found) return null;

                return new OpenCvSharp.Point(
                    match.Location.X + tpl.Width / 2 + originX + anchor.OffsetX,
                    match.Location.Y + tpl.Height / 2 + originY + anchor.OffsetY
                );
            }

            case PlayerAnchorMode.ScreenCenter:
            default:
                return new OpenCvSharp.Point(
                    originX + screen.Width / 2 + anchor.OffsetX,
                    originY + screen.Height / 2 + anchor.OffsetY
                );
        }
    }

    /// <summary>
    /// 등록된 다중 목표 템플릿(좌우 반전 및 배경 테두리 완화 옵션 포함)으로 화면 내 모든 후보를 탐지하고,
    /// 같은 층(Y축) 필터, 타겟 고정(Lock-On) 편향, 최단 거리 기준을 적용해 최적 목표와 전체 후보 목록을 반환합니다.
    /// </summary>
    public static TargetScanResult ScanTargets(
        Mat screen,
        TargetTrackingConfig config,
        OpenCvSharp.Point? playerPos,
        Dictionary<string, Mat> templateCache,
        int originX,
        int originY,
        OpenCvSharp.Point? previousTargetPos = null)
    {
        var emptyPrimary = new TargetMatchInfo(false, new OpenCvSharp.Point(0, 0), new Rect(), 0.0, "", false);
        var allCandidates = new List<TargetMatchInfo>();

        if (config.TargetTemplates == null || config.TargetTemplates.Count == 0)
        {
            return new TargetScanResult(emptyPrimary, allCandidates);
        }

        Rect? roi = config.SearchRoi != null
            ? new Rect(
                config.SearchRoi.X - originX,
                config.SearchRoi.Y - originY,
                config.SearchRoi.Width,
                config.SearchRoi.Height)
            : null;

        bool applyVerticalFilter = config.MovementPreset == TrackingMovementPreset.SideScroller2D &&
                                   config.RestrictVerticalBand &&
                                   playerPos.HasValue;
        int vTol = Math.Max(10, config.VerticalTolerancePx);

        for (int i = 0; i < config.TargetTemplates.Count; i++)
        {
            var item = config.TargetTemplates[i];
            string keyPrefix = $"trk_tpl_{i}_{item.Name}";
            var rawTpl = GetOrLoadTemplate(templateCache, keyPrefix, item.ImagePath, item.ImageBase64);
            if (rawTpl == null) continue;

            var (searchTpl, trimX, trimY) = GetEffectiveTemplate(templateCache, keyPrefix, rawTpl, config.IgnoreBackgroundEdges);
            var matches = ImageMatcher.MatchMultiple(screen, searchTpl, config.AccuracyPercent, roi, maxCandidates: 8);
            CollectCandidates(matches, rawTpl.Width, rawTpl.Height, trimX, trimY, item.Name, false);

            if (config.AllowFlipHorizontal)
            {
                string flipKey = keyPrefix + "_flipY";
                if (!templateCache.TryGetValue(flipKey, out var flippedRaw) || flippedRaw.IsDisposed || flippedRaw.Empty())
                {
                    flippedRaw = new Mat();
                    Cv2.Flip(rawTpl, flippedRaw, FlipMode.Y);
                    templateCache[flipKey] = flippedRaw;
                }
                var (flippedSearch, fTrimX, fTrimY) = GetEffectiveTemplate(templateCache, flipKey, flippedRaw, config.IgnoreBackgroundEdges);
                var flipMatches = ImageMatcher.MatchMultiple(screen, flippedSearch, config.AccuracyPercent, roi, maxCandidates: 8);
                CollectCandidates(flipMatches, flippedRaw.Width, flippedRaw.Height, fTrimX, fTrimY, item.Name, true);
            }
        }

        if (allCandidates.Count == 0)
        {
            return new TargetScanResult(emptyPrimary, allCandidates);
        }

        // 유효 후보(같은 층 필터 통과) 추출
        var validCandidates = allCandidates.Where(c => !c.IsFilteredByVerticalBand).ToList();
        if (validCandidates.Count == 0)
        {
            return new TargetScanResult(emptyPrimary, allCandidates);
        }

        // 1순위: 이전 틱에서 추적 중이던 타겟 근처에 있는 후보(Target Lock-On)로 흔들림 방지
        if (config.EnableTargetLockOn && previousTargetPos.HasValue)
        {
            double lockRadius = Math.Max(30, config.LockOnRadiusPx);
            TargetMatchInfo? lockedBest = null;
            double lockedDist = double.MaxValue;

            foreach (var cand in validCandidates)
            {
                double distToPrev = EuclideanDist(cand.Center, previousTargetPos.Value);
                if (distToPrev <= lockRadius && distToPrev < lockedDist)
                {
                    lockedBest = cand;
                    lockedDist = distToPrev;
                }
            }

            if (lockedBest != null)
            {
                var lockedResult = lockedBest with { IsLockedOn = true };
                return new TargetScanResult(lockedResult, allCandidates);
            }
        }

        // 2순위: 플레이어 기준점에서 가장 가까운 유효 후보 선택 (거리가 비슷하면 유사도 우선)
        TargetMatchInfo primary = validCandidates[0];
        if (playerPos.HasValue)
        {
            primary = validCandidates
                .OrderBy(c => Math.Round(EuclideanDist(c.Center, playerPos.Value) / 25.0))
                .ThenByDescending(c => c.Score)
                .First();
        }
        else
        {
            primary = validCandidates.OrderByDescending(c => c.Score).First();
        }

        return new TargetScanResult(primary, allCandidates);

        void CollectCandidates(List<ImageMatchResult> foundList, int origW, int origH, int trimX, int trimY, string name, bool wasFlipped)
        {
            foreach (var match in foundList)
            {
                if (!match.Found) continue;

                int fullX = match.Location.X - trimX + originX;
                int fullY = match.Location.Y - trimY + originY;
                var center = new OpenCvSharp.Point(fullX + origW / 2, fullY + origH / 2);
                var bounds = new Rect(fullX, fullY, origW, origH);

                // 다중 템플릿/좌우반전 간 동일 대상 중복 제거 (반경 50% 이내 중복 시 높은 점수 유지)
                double dupThreshold = Math.Max(16.0, Math.Min(origW, origH) * 0.55);
                int existingIdx = allCandidates.FindIndex(c => EuclideanDist(c.Center, center) <= dupThreshold);
                bool filteredOut = applyVerticalFilter && Math.Abs(center.Y - playerPos!.Value.Y) > vTol;

                var candidate = new TargetMatchInfo(true, center, bounds, match.Score, name, wasFlipped, filteredOut, false);
                if (existingIdx >= 0)
                {
                    if (candidate.Score > allCandidates[existingIdx].Score)
                    {
                        allCandidates[existingIdx] = candidate;
                    }
                }
                else
                {
                    allCandidates.Add(candidate);
                }
            }
        }
    }

    /// <summary>
    /// 등록된 다중 목표 템플릿 중 현재 화면에서 가장 적합한 목표 1개를 탐색합니다.
    /// </summary>
    public static TargetMatchInfo FindBestTarget(
        Mat screen,
        TargetTrackingConfig config,
        OpenCvSharp.Point? playerPos,
        Dictionary<string, Mat> templateCache,
        int originX,
        int originY,
        OpenCvSharp.Point? previousTargetPos = null)
    {
        return ScanTargets(screen, config, playerPos, templateCache, originX, originY, previousTargetPos).Primary;
    }

    private static (Mat Template, int TrimX, int TrimY) GetEffectiveTemplate(
        Dictionary<string, Mat> cache,
        string baseKey,
        Mat rawTpl,
        bool ignoreBackgroundEdges)
    {
        if (!ignoreBackgroundEdges || rawTpl.Width < 20 || rawTpl.Height < 20)
        {
            return (rawTpl, 0, 0);
        }

        int trimX = Math.Max(2, (int)Math.Round(rawTpl.Width * 0.12));
        int trimY = Math.Max(2, (int)Math.Round(rawTpl.Height * 0.12));
        int innerW = rawTpl.Width - trimX * 2;
        int innerH = rawTpl.Height - trimY * 2;
        if (innerW < 10 || innerH < 10)
        {
            return (rawTpl, 0, 0);
        }

        string coreKey = $"{baseKey}_core_{rawTpl.Width}x{rawTpl.Height}";
        if (!cache.TryGetValue(coreKey, out var coreMat) || coreMat.IsDisposed || coreMat.Empty())
        {
            coreMat = new Mat(rawTpl, new Rect(trimX, trimY, innerW, innerH)).Clone();
            cache[coreKey] = coreMat;
        }
        return (coreMat, trimX, trimY);
    }

    private static double EuclideanDist(OpenCvSharp.Point a, OpenCvSharp.Point b)
    {
        double dx = a.X - b.X;
        double dy = a.Y - b.Y;
        return Math.Sqrt(dx * dx + dy * dy);
    }

    /// <summary>
    /// 캐릭터 기준점과 목표 좌표의 차이를 기반으로 도달 여부와 유지할 이동 키 집합을 계산합니다.
    /// 경계 떨림(Chattering)을 방지하기 위해 히스테리시스 여유 구간을 자동 적용합니다.
    /// </summary>
    public static TrackingStepDecision EvaluateNavigationStep(
        OpenCvSharp.Point playerPos,
        OpenCvSharp.Point targetPos,
        TargetTrackingConfig config,
        bool isAlreadyStopped = false)
    {
        int dx = targetPos.X - playerPos.X;
        int dy = targetPos.Y - playerPos.Y;
        double stopRadius = Math.Max(5, config.StopDistancePx);
        double effectiveThreshold = isAlreadyStopped ? stopRadius * 1.15 : stopRadius;

        double dist = config.MovementPreset == TrackingMovementPreset.SideScroller2D
            ? Math.Abs(dx)
            : Math.Sqrt((double)dx * dx + (double)dy * dy);

        var desired = new HashSet<Keys>();

        if (dist <= effectiveThreshold)
        {
            return new TrackingStepDecision(true, dist, dx, dy, desired, "도달");
        }

        Keys keyLeft = ParseKeyOrDefault(config.KeyLeft, Keys.Left);
        Keys keyRight = ParseKeyOrDefault(config.KeyRight, Keys.Right);
        Keys keyUp = ParseKeyOrDefault(config.KeyUp, Keys.Up);
        Keys keyDown = ParseKeyOrDefault(config.KeyDown, Keys.Down);

        // 축별 미세 떨림 방지 데드존
        double axisDeadzone = Math.Max(10.0, stopRadius * 0.25);
        var dirParts = new List<string>();

        switch (config.MovementPreset)
        {
            case TrackingMovementPreset.SideScroller2D:
                if (dx > axisDeadzone)
                {
                    desired.Add(keyRight);
                    dirParts.Add("→");
                }
                else if (dx < -axisDeadzone)
                {
                    desired.Add(keyLeft);
                    dirParts.Add("←");
                }
                break;

            case TrackingMovementPreset.TopDown4Way:
                if (Math.Abs(dx) >= Math.Abs(dy))
                {
                    if (dx > 0) { desired.Add(keyRight); dirParts.Add("→"); }
                    else { desired.Add(keyLeft); dirParts.Add("←"); }
                }
                else
                {
                    if (dy > 0) { desired.Add(keyDown); dirParts.Add("↓"); }
                    else { desired.Add(keyUp); dirParts.Add("↑"); }
                }
                break;

            case TrackingMovementPreset.TopDown8Way:
                if (dx > axisDeadzone) { desired.Add(keyRight); dirParts.Add("→"); }
                else if (dx < -axisDeadzone) { desired.Add(keyLeft); dirParts.Add("←"); }

                if (dy > axisDeadzone) { desired.Add(keyDown); dirParts.Add("↓"); }
                else if (dy < -axisDeadzone) { desired.Add(keyUp); dirParts.Add("↑"); }

                // 대각 데드존 경계에서 둘 다 비어있으면 주축 1개 선택
                if (desired.Count == 0)
                {
                    if (Math.Abs(dx) >= Math.Abs(dy))
                    {
                        desired.Add(dx >= 0 ? keyRight : keyLeft);
                        dirParts.Add(dx >= 0 ? "→" : "←");
                    }
                    else
                    {
                        desired.Add(dy >= 0 ? keyDown : keyUp);
                        dirParts.Add(dy >= 0 ? "↓" : "↑");
                    }
                }
                break;

            case TrackingMovementPreset.MouseMove:
                if (dx > axisDeadzone) dirParts.Add("→");
                else if (dx < -axisDeadzone) dirParts.Add("←");
                if (dy > axisDeadzone) dirParts.Add("↓");
                else if (dy < -axisDeadzone) dirParts.Add("↑");
                break;
        }

        string dirLabel = dirParts.Count > 0 ? string.Join("", dirParts) : "•";
        return new TrackingStepDecision(false, dist, dx, dy, desired, dirLabel);
    }

    /// <summary>
    /// 폐루프 시각 추적 이동을 실행하고, 종료/예외/일시정지 시 모든 보유 입력을 반드시 해제합니다.
    /// </summary>
    public static TrackingExecutionResult ExecuteMoveUntilReached(
        TargetTrackingConfig config,
        PlayerAnchorConfig anchor,
        Dictionary<string, Mat> templateCache,
        ConcurrentDictionary<string, double>? runtimeVariables,
        Func<bool> shouldCancel,
        Func<bool> isPaused,
        ManualResetEventSlim? pauseEvent,
        Action<string>? log = null,
        Func<Mat?>? screenProvider = null,
        (int OriginX, int OriginY)? originOverride = null,
        Action<Keys>? keyDownAction = null,
        Action<Keys>? keyUpAction = null,
        Action<Keys>? keyTapAction = null,
        Action<int, int>? mouseStepClickAction = null)
    {
        if (config.TargetTemplates == null || config.TargetTemplates.Count == 0)
        {
            log?.Invoke("  - ⚠️ [목표까지 이동] 등록된 목표 이미지가 없습니다.");
            return new TrackingExecutionResult(TrackingOutcome.NoTargetTemplate, null, null, 0, 0, 0);
        }

        var origin = originOverride ?? (ScreenCapture.VirtualScreenBounds.Left, ScreenCapture.VirtualScreenBounds.Top);
        var heldKeys = new HashSet<Keys>();
        var loopCtrl = new PrecisionLoopController();
        var totalSw = Stopwatch.StartNew();

        Action<Keys> doKeyDown = keyDownAction ?? (k => WindowsInputSimulator.SendKeyDown(k, 0));
        Action<Keys> doKeyUp = keyUpAction ?? (k => WindowsInputSimulator.SendKeyUp(k, 0));
        Action<Keys> doKeyTap = keyTapAction ?? (k => WindowsInputSimulator.SendKeyPress(k, 40, 20));
        Action<int, int> doMouseStep = mouseStepClickAction ?? ((x, y) => WindowsInputSimulator.SendMouseClick(x, y, MouseButtonType.Left, 30, 0));

        OpenCvSharp.Point? lastPlayerPos = null;
        OpenCvSharp.Point? lastTargetPos = null;
        double lastDist = double.MaxValue;

        long? targetLostSinceMs = null;
        long stuckWindowStartMs = 0;
        double stuckRefDist = double.MaxValue;
        long lastMouseClickMs = -9999;
        int unstuckCount = 0;
        int tickMs = Math.Clamp(config.TickIntervalMs, 15, 500);
        int maxDurationMs = Math.Clamp(config.MaxDurationMs, 200, 60000);
        int graceMs = Math.Clamp(config.TargetLostGraceMs, 0, 5000);
        int stuckCheckMs = Math.Clamp(config.StuckCheckMs, 300, 15000);

        bool hasUnstuckKey = !string.IsNullOrWhiteSpace(config.UnstuckKey) &&
                             !config.UnstuckKey.Equals("None", StringComparison.OrdinalIgnoreCase) &&
                             Enum.TryParse<Keys>(config.UnstuckKey, true, out var unstuckKey);
        Keys parsedUnstuckKey = hasUnstuckKey && Enum.TryParse<Keys>(config.UnstuckKey, true, out var uk) ? uk : Keys.Space;

        void ReleaseHeldKeys()
        {
            foreach (var k in heldKeys.ToList())
            {
                try { doKeyUp(k); } catch { }
            }
            heldKeys.Clear();
        }

        void SyncHeldKeys(HashSet<Keys> desired)
        {
            // 불필요해진 키를 먼저 해제하여 반대 방향 동시 눌림 방지
            foreach (var k in heldKeys.ToList())
            {
                if (!desired.Contains(k))
                {
                    doKeyUp(k);
                    heldKeys.Remove(k);
                }
            }
            foreach (var k in desired)
            {
                if (!heldKeys.Contains(k))
                {
                    doKeyDown(k);
                    heldKeys.Add(k);
                }
            }
        }

        try
        {
            loopCtrl.Reset();

            while (true)
            {
                if (shouldCancel())
                {
                    ReleaseHeldKeys();
                    return new TrackingExecutionResult(TrackingOutcome.Cancelled, lastPlayerPos, lastTargetPos, lastDist == double.MaxValue ? 0 : lastDist, (int)totalSw.ElapsedMilliseconds, unstuckCount);
                }

                if (isPaused())
                {
                    ReleaseHeldKeys();
                    pauseEvent?.Wait(200);
                    if (shouldCancel())
                    {
                        return new TrackingExecutionResult(TrackingOutcome.Cancelled, lastPlayerPos, lastTargetPos, lastDist == double.MaxValue ? 0 : lastDist, (int)totalSw.ElapsedMilliseconds, unstuckCount);
                    }
                    if (isPaused()) continue;
                    loopCtrl.Reset();
                }

                long elapsed = totalSw.ElapsedMilliseconds;
                if (elapsed >= maxDurationMs)
                {
                    ReleaseHeldKeys();
                    log?.Invoke($"  - ⏱️ [목표까지 이동] 최대 추적 시간({maxDurationMs}ms) 초과로 추적을 종료합니다.");
                    return new TrackingExecutionResult(TrackingOutcome.Timeout, lastPlayerPos, lastTargetPos, lastDist == double.MaxValue ? 0 : lastDist, (int)elapsed, unstuckCount);
                }

                Mat? frame = null;
                try
                {
                    frame = screenProvider != null ? screenProvider() : ScreenCapture.CaptureScreen();
                    if (frame == null)
                    {
                        loopCtrl.WaitForNextTick(tickMs, () => shouldCancel() || isPaused());
                        continue;
                    }

                    var playerPos = ResolvePlayerAnchor(frame, anchor, templateCache, origin.OriginX, origin.OriginY);
                    if (!playerPos.HasValue)
                    {
                        targetLostSinceMs ??= elapsed;
                        if (elapsed - targetLostSinceMs.Value >= graceMs)
                        {
                            ReleaseHeldKeys();
                            log?.Invoke("  - ⚠️ [목표까지 이동] 캐릭터 기준점 마커를 찾을 수 없어 추적을 중단합니다.");
                            return new TrackingExecutionResult(TrackingOutcome.TargetLost, lastPlayerPos, lastTargetPos, lastDist == double.MaxValue ? 0 : lastDist, (int)elapsed, unstuckCount);
                        }
                        loopCtrl.WaitForNextTick(tickMs, () => shouldCancel() || isPaused());
                        continue;
                    }
                    lastPlayerPos = playerPos.Value;

                    var target = FindBestTarget(frame, config, playerPos, templateCache, origin.OriginX, origin.OriginY, previousTargetPos: lastTargetPos);
                    if (!target.Found)
                    {
                        targetLostSinceMs ??= elapsed;
                        if (elapsed - targetLostSinceMs.Value >= graceMs)
                        {
                            ReleaseHeldKeys();
                            log?.Invoke($"  - 🔍 [목표까지 이동] 목표 유실 ({graceMs}ms 유예 초과)으로 추적을 종료합니다.");
                            return new TrackingExecutionResult(TrackingOutcome.TargetLost, lastPlayerPos, lastTargetPos, lastDist == double.MaxValue ? 0 : lastDist, (int)elapsed, unstuckCount);
                        }
                        // 짧은 유예 시간 동안은 기존 관성 유지 또는 대기
                        loopCtrl.WaitForNextTick(tickMs, () => shouldCancel() || isPaused());
                        continue;
                    }

                    // 목표 정상 감지 -> 유실 타이머 초기화
                    targetLostSinceMs = null;
                    lastTargetPos = target.Center;

                    var step = EvaluateNavigationStep(playerPos.Value, target.Center, config, isAlreadyStopped: false);
                    lastDist = step.DistancePx;

                    if (runtimeVariables != null)
                    {
                        runtimeVariables["_last_target_x"] = target.Center.X;
                        runtimeVariables["_last_target_y"] = target.Center.Y;
                        runtimeVariables["_last_target_dist"] = Math.Round(step.DistancePx, 1);
                    }

                    if (step.IsReached)
                    {
                        ReleaseHeldKeys();
                        log?.Invoke($"  - ✅ [목표까지 이동] 사거리 도달 완료! (거리: {step.DistancePx:F0}px <= {config.StopDistancePx}px, 소요: {elapsed}ms)");
                        return new TrackingExecutionResult(TrackingOutcome.Reached, lastPlayerPos, lastTargetPos, step.DistancePx, (int)elapsed, unstuckCount);
                    }

                    // 이동 입력 적용
                    if (config.MovementPreset == TrackingMovementPreset.MouseMove)
                    {
                        if (elapsed - lastMouseClickMs >= Math.Max(120, tickMs * 3))
                        {
                            double len = Math.Max(1.0, Math.Sqrt((double)step.DeltaX * step.DeltaX + (double)step.DeltaY * step.DeltaY));
                            double clickDist = Math.Min(len, Math.Max(config.StopDistancePx * 1.5, 160.0));
                            int clickX = playerPos.Value.X + (int)Math.Round(step.DeltaX / len * clickDist);
                            int clickY = playerPos.Value.Y + (int)Math.Round(step.DeltaY / len * clickDist);
                            doMouseStep(clickX, clickY);
                            lastMouseClickMs = elapsed;
                        }
                    }
                    else
                    {
                        SyncHeldKeys(step.DesiredKeys);
                    }

                    // 끼임(Stuck) 감지: 일정 시간 동안 목표와의 거리가 줄어들지 않으면 보조 키 입력
                    if (stuckRefDist == double.MaxValue)
                    {
                        stuckRefDist = step.DistancePx;
                        stuckWindowStartMs = elapsed;
                    }
                    else if (step.DistancePx <= stuckRefDist - config.StuckMinProgressPx)
                    {
                        stuckRefDist = step.DistancePx;
                        stuckWindowStartMs = elapsed;
                    }
                    else if (elapsed - stuckWindowStartMs >= stuckCheckMs)
                    {
                        stuckWindowStartMs = elapsed;
                        stuckRefDist = step.DistancePx;
                        if (hasUnstuckKey)
                        {
                            unstuckCount++;
                            log?.Invoke($"  - 🦘 [끼임 복구] 거리 변화 미달로 보조 키 [{parsedUnstuckKey}] 실행 (거리: {step.DistancePx:F0}px)");
                            doKeyTap(parsedUnstuckKey);
                        }
                    }
                }
                finally
                {
                    frame?.Dispose();
                }

                loopCtrl.WaitForNextTick(tickMs, () => shouldCancel() || isPaused());
            }
        }
        finally
        {
            ReleaseHeldKeys();
        }
    }

    public static Mat? GetOrLoadTemplate(
        Dictionary<string, Mat> cache,
        string cacheKey,
        string? imagePath,
        string? imageBase64)
    {
        string uniqueKey = $"{cacheKey}_{(imagePath ?? "")}_{(imageBase64?.Length ?? 0)}";
        if (cache.TryGetValue(uniqueKey, out var cached) && !cached.IsDisposed && !cached.Empty())
        {
            return cached;
        }

        Mat? loaded = null;
        try
        {
            if (!string.IsNullOrEmpty(imagePath) && File.Exists(imagePath))
            {
                loaded = Cv2.ImRead(imagePath, ImreadModes.Color);
            }
            else if (!string.IsNullOrEmpty(imageBase64))
            {
                byte[] bytes = Convert.FromBase64String(imageBase64);
                loaded = Cv2.ImDecode(bytes, ImreadModes.Color);
            }
        }
        catch
        {
            loaded?.Dispose();
            loaded = null;
        }

        if (loaded != null && !loaded.Empty())
        {
            cache[uniqueKey] = loaded;
            return loaded;
        }

        loaded?.Dispose();
        return null;
    }

    private static Keys ParseKeyOrDefault(string? keyName, Keys fallback)
    {
        if (!string.IsNullOrWhiteSpace(keyName) && Enum.TryParse<Keys>(keyName, true, out var parsed))
        {
            return parsed;
        }
        return fallback;
    }
}
