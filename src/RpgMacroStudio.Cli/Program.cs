using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;
using System.Threading;
using OpenCvSharp;
using RpgMacroHarness.Core;
using RpgMacroHarness.Data;
using RpgMacroHarness.Input;
using RpgMacroHarness.Tests;
using RpgMacroHarness.Vision;

namespace RpgMacroStudio.Cli;

/// <summary>
/// RpgMacroStudio.Core 엔진을 GUI 창 없이 터미널에서 직접 제어·진단·실행하는 CLI 진입점입니다.
/// </summary>
internal static class Program
{
    private static readonly JsonSerializerOptions JsonOutOptions = new()
    {
        WriteIndented = true,
        Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping
    };

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            Console.OutputEncoding = Encoding.UTF8;
            Console.InputEncoding = Encoding.UTF8;
        }
        catch { }

        AppSettings.Load();

        if (args.Length == 0)
        {
            PrintUsage();
            return 0;
        }

        string cmd = args[0].Trim().ToLowerInvariant();
        string[] rest = args.Skip(1).ToArray();

        return cmd switch
        {
            "help" or "-h" or "--help" => HandleHelp(),
            "version" or "-v" or "--version" => HandleVersion(),
            "run" => HandleRun(rest),
            "inspect" or "validate" => HandleInspect(rest),
            "scan" => HandleScan(rest),
            "init" => HandleInit(rest),
            "add-target" => HandleAddTarget(rest),
            "set-anchor" => HandleSetAnchor(rest),
            "tune" => HandleTune(rest),
            "schema" => HandleSchema(rest),
            "test" or "--test" => HandleTest(),
            _ => HandleUnknown(cmd)
        };
    }

    private static int HandleHelp()
    {
        PrintUsage();
        return 0;
    }

    private static int HandleVersion()
    {
        Console.WriteLine($"{VersionInfo.AppName} CLI v{VersionInfo.CurrentVersion}");
        return 0;
    }

    private static int HandleUnknown(string cmd)
    {
        Console.Error.WriteLine($"[오류] 알 수 없는 명령입니다: '{cmd}'");
        PrintUsage();
        return 2;
    }

    private static void PrintUsage()
    {
        Console.WriteLine($"RPG Macro Studio CLI (rpgmacro) v{VersionInfo.CurrentVersion}");
        Console.WriteLine("GUI 없이 RpgMacroStudio.Core 엔진을 실행·검증·진단하는 커맨드라인 도구입니다.");
        Console.WriteLine();
        Console.WriteLine("사용법:");
        Console.WriteLine("  rpgmacro run <profile.json> [--state <이름>] [--duration <초>] [--interval <ms>] [--dry-run]");
        Console.WriteLine("  rpgmacro inspect <profile.json> [--json]");
        Console.WriteLine("  rpgmacro scan <profile.json> [--image <screenshot.png>] [--json]");
        Console.WriteLine("  rpgmacro init <template> [-o <output.json>] [--lang ko|en]");
        Console.WriteLine("  rpgmacro add-target <profile.json> <image.png> [--event <이름>] [--name <라벨>] [--replace]");
        Console.WriteLine("  rpgmacro set-anchor <profile.json> --mode <center|marker|fixed> [--image <marker.png>] [--offset-x N] [--offset-y N] [--x N] [--y N]");
        Console.WriteLine("  rpgmacro tune <profile.json> [--event <이름>] [--stop-dist N] [--y-tol N] [--y-band on|off] [--accuracy N] [--timeout N] [--preset 2d|4way|8way|mouse] [--lock-on on|off] [--inner-core on|off] [--flip on|off] [--unstuck Key]");
        Console.WriteLine("  rpgmacro schema [--json]");
        Console.WriteLine("  rpgmacro test");
        Console.WriteLine("  rpgmacro version | help");
        Console.WriteLine();
        Console.WriteLine($"사용 가능한 init 템플릿: {string.Join(", ", ProfileInspectorService.AvailablePresets)}");
        Console.WriteLine();
        Console.WriteLine("예시 (폐루프 자동 튜닝 워크플로우):");
        Console.WriteLine("  rpgmacro init tracking -o hunt.json");
        Console.WriteLine("  rpgmacro add-target hunt.json monster.png --name Slime");
        Console.WriteLine("  rpgmacro scan hunt.json --image screen.png --json");
        Console.WriteLine("  rpgmacro tune hunt.json --stop-dist 85 --y-tol 90 --accuracy 80");
        Console.WriteLine("  rpgmacro run hunt.json --duration 300");
    }

    private static int HandleInit(string[] args)
    {
        if (args.Length == 0 || args[0].StartsWith("-"))
        {
            Console.Error.WriteLine($"[오류] 템플릿 이름을 지정하세요. 사용 가능: {string.Join(", ", ProfileInspectorService.AvailablePresets)}");
            return 2;
        }

        string template = args[0];
        string? outputPath = GetOptionValue(args, "-o", "--output");
        string lang = GetOptionValue(args, "--lang") ?? "ko";
        bool ko = !lang.Equals("en", StringComparison.OrdinalIgnoreCase);

        var profile = ProfileInspectorService.CreatePresetProfile(template, ko);
        if (profile == null)
        {
            Console.Error.WriteLine($"[오류] 지원하지 않는 템플릿입니다: '{template}'");
            Console.Error.WriteLine($"사용 가능한 템플릿: {string.Join(", ", ProfileInspectorService.AvailablePresets)}");
            return 2;
        }

        outputPath ??= $"{template.ToLowerInvariant()}_profile.json";
        string fullPath = Path.GetFullPath(outputPath);
        string? dir = Path.GetDirectoryName(fullPath);
        if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
        {
            Directory.CreateDirectory(dir);
        }

        MacroEventProfileManager.SaveToFile(fullPath, profile);
        Console.WriteLine($"[완료] '{template}' 프리셋 프로필을 생성했습니다: {fullPath}");
        Console.WriteLine($"  • 상태({profile.States.Count}개): {string.Join(", ", profile.States)}");
        Console.WriteLine($"  • 시작 상태: {profile.InitialState} | 이벤트: {profile.Events.Count}개");
        return 0;
    }

    private static int HandleInspect(string[] args)
    {
        string? profilePath = args.FirstOrDefault(a => !a.StartsWith("-"));
        bool asJson = HasFlag(args, "--json");

        if (string.IsNullOrWhiteSpace(profilePath) || !File.Exists(profilePath))
        {
            Console.Error.WriteLine($"[오류] 프로필 파일을 찾을 수 없습니다: '{profilePath ?? "(미지정)"}'");
            return 2;
        }

        MacroEventProfile? profile;
        try
        {
            profile = MacroEventProfileManager.LoadFromString(File.ReadAllText(profilePath, Encoding.UTF8));
        }
        catch (Exception ex)
        {
            Console.Error.WriteLine($"[오류] 프로필 파싱 실패: {ex.Message}");
            return 1;
        }

        var report = ProfileInspectorService.ValidateProfile(profile);

        if (asJson)
        {
            var payload = new
            {
                file = Path.GetFullPath(profilePath),
                profileName = profile?.ProfileName ?? "",
                initialState = profile?.InitialState ?? "",
                checkIntervalMs = profile?.CheckIntervalMs ?? 0,
                playerAnchor = profile?.PlayerAnchor?.Mode.ToString() ?? "ScreenCenter",
                validation = report
            };
            Console.WriteLine(JsonSerializer.Serialize(payload, JsonOutOptions));
            return report.IsValid ? 0 : 1;
        }

        Console.WriteLine("============================================================");
        Console.WriteLine($" 프로필 진단 보고서: {profile!.ProfileName}");
        Console.WriteLine("============================================================");
        Console.WriteLine($"  • 파일 경로 : {Path.GetFullPath(profilePath)}");
        Console.WriteLine($"  • 시작 상태 : {profile.InitialState} | 점검 주기: {profile.CheckIntervalMs}ms");
        Console.WriteLine($"  • 캐릭터 기준점 : {profile.PlayerAnchor.Mode} (Offset: {profile.PlayerAnchor.OffsetX}, {profile.PlayerAnchor.OffsetY})");
        Console.WriteLine($"  • 규모 요약 : 상태 {report.StateCount}개 / 이벤트 {report.EventCount}개 (활성 {report.EnabledEventCount}개) / 행동 {report.ActionCount}개");
        Console.WriteLine();

        foreach (var state in profile.States)
        {
            var evts = profile.Events.Where(e =>
                (MacroEventProfile.IsGlobalState(state) && MacroEventProfile.IsGlobalState(e.StateTag)) ||
                (!MacroEventProfile.IsGlobalState(state) && e.StateTag == state)).ToList();

            Console.WriteLine($"  [{state}] ({evts.Count}개 이벤트)");
            foreach (var evt in evts)
            {
                string status = evt.IsEnabled ? "ON " : "OFF";
                string par = evt.IsParallel ? "병렬" : "직렬";
                Console.WriteLine($"    - ({status}/{par}) {evt.Name} : 조건 {evt.Triggers.Count}개 ➔ 행동 {evt.Actions.Count}개");
                foreach (var act in evt.Actions)
                {
                    Console.WriteLine($"        • [{act.Type}] {act.Description}");
                }
            }
        }

        Console.WriteLine();
        if (report.Errors.Count > 0)
        {
            Console.WriteLine($"  ❌ 오류 ({report.Errors.Count}건):");
            foreach (var err in report.Errors) Console.WriteLine($"     - {err}");
        }
        if (report.Warnings.Count > 0)
        {
            Console.WriteLine($"  ⚠️ 경고 ({report.Warnings.Count}건):");
            foreach (var warn in report.Warnings) Console.WriteLine($"     - {warn}");
        }
        if (report.IsValid)
        {
            Console.WriteLine("  ✔ 유효성 검사 통과 (실행 가능)");
        }

        return report.IsValid ? 0 : 1;
    }

    private static int HandleScan(string[] args)
    {
        string? profilePath = args.FirstOrDefault(a => !a.StartsWith("-"));
        string? imageOverridePath = GetOptionValue(args, "--image", "-m");
        bool asJson = HasFlag(args, "--json");

        if (string.IsNullOrWhiteSpace(profilePath) || !File.Exists(profilePath))
        {
            Console.Error.WriteLine($"[오류] 프로필 파일을 찾을 수 없습니다: '{profilePath ?? "(미지정)"}'");
            return 2;
        }

        var profile = MacroEventProfileManager.LoadFromString(File.ReadAllText(profilePath, Encoding.UTF8));
        if (profile == null)
        {
            Console.Error.WriteLine("[오류] 프로필을 불러올 수 없습니다.");
            return 1;
        }

        var vs = ScreenCapture.VirtualScreenBounds;
        int originX = string.IsNullOrWhiteSpace(imageOverridePath) ? vs.Left : 0;
        int originY = string.IsNullOrWhiteSpace(imageOverridePath) ? vs.Top : 0;

        var cache = new Dictionary<string, Mat>();
        Mat? screen = null;
        try
        {
            if (!string.IsNullOrWhiteSpace(imageOverridePath))
            {
                if (!File.Exists(imageOverridePath))
                {
                    Console.Error.WriteLine($"[오류] 입력 스크린샷 파일을 찾을 수 없습니다: '{imageOverridePath}'");
                    return 2;
                }
                screen = Cv2.ImRead(imageOverridePath, ImreadModes.Color);
                if (screen.Empty())
                {
                    Console.Error.WriteLine($"[오류] 스크린샷 이미지를 디코딩할 수 없습니다: '{imageOverridePath}'");
                    return 1;
                }
            }
            else
            {
                try
                {
                    screen = ScreenCapture.CaptureScreen();
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"[오류] 활성 데스크톱 화면 캡처에 실패했습니다 ({ex.Message}). 잠금 화면이나 비대화형 세션에서는 '--image <파일경로>' 옵션을 사용하세요.");
                    return 1;
                }
            }

            var playerPos = TargetTrackerEngine.ResolvePlayerAnchor(screen, profile.PlayerAnchor, cache, originX, originY);

            var trackingResults = new List<object>();
            foreach (var evt in profile.Events)
            {
                foreach (var act in evt.Actions.Where(a => a.Type == ActionType.MoveUntilReached))
                {
                    var cfg = act.TrackingConfig ?? new TargetTrackingConfig();
                    var scan = TargetTrackerEngine.ScanTargets(screen, cfg, playerPos, cache, originX, originY);
                    TrackingStepDecision? step = (playerPos.HasValue && scan.Primary.Found)
                        ? TargetTrackerEngine.EvaluateNavigationStep(playerPos.Value, scan.Primary.Center, cfg)
                        : null;

                    trackingResults.Add(new
                    {
                        eventName = evt.Name,
                        stateTag = evt.StateTag,
                        movementPreset = cfg.MovementPreset.ToString(),
                        stopDistancePx = cfg.StopDistancePx,
                        primaryFound = scan.Primary.Found,
                        primaryCenter = scan.Primary.Found ? new { x = scan.Primary.Center.X, y = scan.Primary.Center.Y } : null,
                        primaryScore = Math.Round(scan.Primary.Score * 100.0, 1),
                        direction = step?.DirectionLabel ?? "-",
                        distancePx = step != null ? Math.Round(step.DistancePx, 1) : (double?)null,
                        isReached = step?.IsReached ?? false,
                        totalCandidates = scan.AllCandidates.Count,
                        filteredByYBand = scan.AllCandidates.Count(c => c.IsFilteredByVerticalBand)
                    });
                }
            }

            if (asJson)
            {
                var outObj = new
                {
                    source = string.IsNullOrWhiteSpace(imageOverridePath) ? "live_screen" : Path.GetFullPath(imageOverridePath),
                    screenSize = new { width = screen.Width, height = screen.Height },
                    playerAnchor = playerPos.HasValue ? new { x = playerPos.Value.X, y = playerPos.Value.Y, mode = profile.PlayerAnchor.Mode.ToString() } : null,
                    trackingActions = trackingResults
                };
                Console.WriteLine(JsonSerializer.Serialize(outObj, JsonOutOptions));
            }
            else
            {
                Console.WriteLine($"[화면 스캔 완료] 해상도: {screen.Width}x{screen.Height}");
                Console.WriteLine(playerPos.HasValue
                    ? $"  🔵 캐릭터 기준점 ({profile.PlayerAnchor.Mode}): ({playerPos.Value.X}, {playerPos.Value.Y})"
                    : $"  ⚠️ 캐릭터 기준점 마커를 찾지 못했습니다 ({profile.PlayerAnchor.Mode})");

                if (trackingResults.Count == 0)
                {
                    Console.WriteLine("  ℹ️ 프로필에 '목표까지 이동(MoveUntilReached)' 액션이 없습니다.");
                }
                else
                {
                    foreach (dynamic r in trackingResults)
                    {
                        string status = r.primaryFound
                            ? (r.isReached ? $"✅ 사거리 도달 ({r.distancePx}px)" : $"🎯 추적 필요: {r.direction} {r.distancePx}px (유사도 {r.primaryScore}%)")
                            : $"🔴 미감지 (다른 층 제외 {r.filteredByYBand}개)";
                        Console.WriteLine($"  • [{r.stateTag}] {r.eventName} (후보 {r.totalCandidates}개) -> {status}");
                    }
                }
            }
            return 0;
        }
        finally
        {
            screen?.Dispose();
            foreach (var m in cache.Values) m.Dispose();
        }
    }

    private static int HandleRun(string[] args)
    {
        string? profilePath = args.FirstOrDefault(a => !a.StartsWith("-"));
        string? overrideState = GetOptionValue(args, "--state", "-s");
        string? durationStr = GetOptionValue(args, "--duration", "-d");
        string? intervalStr = GetOptionValue(args, "--interval", "-i");
        bool dryRun = HasFlag(args, "--dry-run");

        if (string.IsNullOrWhiteSpace(profilePath) || !File.Exists(profilePath))
        {
            Console.Error.WriteLine($"[오류] 프로필 파일을 찾을 수 없습니다: '{profilePath ?? "(미지정)"}'");
            return 2;
        }

        var profile = MacroEventProfileManager.LoadFromString(File.ReadAllText(profilePath, Encoding.UTF8));
        if (profile == null)
        {
            Console.Error.WriteLine("[오류] 프로필을 불러올 수 없습니다.");
            return 1;
        }

        if (!string.IsNullOrWhiteSpace(overrideState))
        {
            profile.InitialState = overrideState;
        }
        if (int.TryParse(intervalStr, out int customInterval) && customInterval >= 10)
        {
            profile.CheckIntervalMs = customInterval;
        }

        var report = ProfileInspectorService.ValidateProfile(profile);
        if (!report.IsValid)
        {
            Console.Error.WriteLine("[오류] 프로필 유효성 검사 실패로 실행을 중단합니다:");
            foreach (var err in report.Errors) Console.Error.WriteLine($"  - {err}");
            return 1;
        }

        int durationSec = 0;
        if (!string.IsNullOrWhiteSpace(durationStr) && (!int.TryParse(durationStr, out durationSec) || durationSec <= 0))
        {
            Console.Error.WriteLine($"[오류] 잘못된 --duration 값입니다: '{durationStr}' (양의 정수 초 입력)");
            return 2;
        }

        if (dryRun)
        {
            Console.WriteLine($"[DRY-RUN] 실제 OS 입력을 보내지 않고 실행 계획만 검증합니다.");
            Console.WriteLine($"  • 프로필: {profile.ProfileName}");
            Console.WriteLine($"  • 시작 상태: {profile.InitialState} | 틱 주기: {profile.CheckIntervalMs}ms");
            Console.WriteLine($"  • 활성 이벤트: {report.EnabledEventCount}개 / 총 행동: {report.ActionCount}개");
            if (durationSec > 0) Console.WriteLine($"  • 제한 시간: {durationSec}초");
            Console.WriteLine("  ✔ Dry-Run 검증 통과");
            return 0;
        }

        Console.WriteLine($"▶ [CLI 실행] '{profile.ProfileName}' 가동 (시작 상태: [{profile.InitialState}], 주기: {profile.CheckIntervalMs}ms)");
        Console.WriteLine($"  🚨 종료 방법: Ctrl+C 또는 비상정지 키 [{AppSettings.Current.EmergencyStopHotkey}]");
        if (durationSec > 0)
        {
            Console.WriteLine($"  ⏱️ 자동 종료 타이머: {durationSec}초 후 정상 종료");
        }

        var harness = new EventMacroHarness(profile);
        harness.OnLog += msg => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] {msg}");
        harness.OnStateChanged += st => Console.WriteLine($"[{DateTime.Now:HH:mm:ss}] ★ 현재 상태 변경: [{st}]");

        ConsoleCancelEventHandler cancelHandler = (s, e) =>
        {
            e.Cancel = true;
            Console.WriteLine("\n[중단 요청] Ctrl+C 감지 — 모든 물리적 입력을 해제하고 종료합니다...");
            harness.Stop();
        };
        Console.CancelKeyPress += cancelHandler;

        System.Threading.Timer? durationTimer = null;
        if (durationSec > 0)
        {
            durationTimer = new System.Threading.Timer(_ =>
            {
                Console.WriteLine($"\n[타이머 종료] 설정된 실행 시간({durationSec}초)에 도달하여 정상 종료합니다.");
                harness.Stop();
            }, null, durationSec * 1000, Timeout.Infinite);
        }

        try
        {
            harness.Start();
        }
        finally
        {
            durationTimer?.Dispose();
            Console.CancelKeyPress -= cancelHandler;
            WindowsInputSimulator.ReleaseAllPressedInputs();
        }

        Console.WriteLine("⏹ [CLI 종료] 매크로 실행이 안전하게 종료되었습니다.");
        return 0;
    }

    private static int HandleAddTarget(string[] args)
    {
        var positional = GetPositionalArgs(args, "--event", "-e", "--name", "-n");
        if (positional.Count < 2)
        {
            Console.Error.WriteLine("[오류] 사용법: rpgmacro add-target <profile.json> <image.png> [--event <이름>] [--name <라벨>] [--replace]");
            return 2;
        }

        string profilePath = positional[0];
        string imagePath = positional[1];
        string? eventFilter = GetOptionValue(args, "--event", "-e");
        string? customName = GetOptionValue(args, "--name", "-n");
        bool replace = HasFlag(args, "--replace");

        if (!File.Exists(profilePath))
        {
            Console.Error.WriteLine($"[오류] 프로필 파일을 찾을 수 없습니다: '{profilePath}'");
            return 2;
        }
        if (!File.Exists(imagePath))
        {
            Console.Error.WriteLine($"[오류] 이미지 파일을 찾을 수 없습니다: '{imagePath}'");
            return 2;
        }

        var profile = MacroEventProfileManager.LoadFromString(File.ReadAllText(profilePath, Encoding.UTF8));
        if (profile == null)
        {
            Console.Error.WriteLine("[오류] 프로필을 불러올 수 없습니다.");
            return 1;
        }

        byte[] imgBytes = File.ReadAllBytes(imagePath);
        string label = customName ?? Path.GetFileNameWithoutExtension(imagePath);
        var (ok, msg, count) = ProfileInspectorService.AddTargetTemplate(profile, imgBytes, label, Path.GetFullPath(imagePath), eventFilter, replace);
        if (!ok)
        {
            Console.Error.WriteLine($"[오류] {msg}");
            return 1;
        }

        MacroEventProfileManager.SaveToFile(Path.GetFullPath(profilePath), profile);
        Console.WriteLine($"[완료] {msg} (총 등록 목표: {count}개)");
        return 0;
    }

    private static int HandleSetAnchor(string[] args)
    {
        var positional = GetPositionalArgs(args, "--mode", "-m", "--image", "--offset-x", "--offset-y", "--x", "--y", "--accuracy");
        if (positional.Count < 1)
        {
            Console.Error.WriteLine("[오류] 사용법: rpgmacro set-anchor <profile.json> --mode <center|marker|fixed> [옵션]");
            return 2;
        }

        string profilePath = positional[0];
        if (!File.Exists(profilePath))
        {
            Console.Error.WriteLine($"[오류] 프로필 파일을 찾을 수 없습니다: '{profilePath}'");
            return 2;
        }

        var profile = MacroEventProfileManager.LoadFromString(File.ReadAllText(profilePath, Encoding.UTF8));
        if (profile == null)
        {
            Console.Error.WriteLine("[오류] 프로필을 불러올 수 없습니다.");
            return 1;
        }

        string? modeStr = GetOptionValue(args, "--mode", "-m");
        if (!string.IsNullOrWhiteSpace(modeStr))
        {
            profile.PlayerAnchor.Mode = modeStr.Trim().ToLowerInvariant() switch
            {
                "marker" or "imagemarker" or "image" => PlayerAnchorMode.ImageMarker,
                "fixed" or "fixedcoordinate" or "coord" => PlayerAnchorMode.FixedCoordinate,
                _ => PlayerAnchorMode.ScreenCenter
            };
        }

        if (int.TryParse(GetOptionValue(args, "--offset-x"), out int ox)) profile.PlayerAnchor.OffsetX = ox;
        if (int.TryParse(GetOptionValue(args, "--offset-y"), out int oy)) profile.PlayerAnchor.OffsetY = oy;
        if (int.TryParse(GetOptionValue(args, "--x"), out int fx)) profile.PlayerAnchor.FixedX = fx;
        if (int.TryParse(GetOptionValue(args, "--y"), out int fy)) profile.PlayerAnchor.FixedY = fy;
        if (double.TryParse(GetOptionValue(args, "--accuracy"), out double acc)) profile.PlayerAnchor.MarkerAccuracyPercent = Math.Clamp(acc, 40.0, 100.0);

        string? markerImg = GetOptionValue(args, "--image");
        if (!string.IsNullOrWhiteSpace(markerImg))
        {
            if (!File.Exists(markerImg))
            {
                Console.Error.WriteLine($"[오류] 마커 이미지 파일을 찾을 수 없습니다: '{markerImg}'");
                return 2;
            }
            byte[] bytes = File.ReadAllBytes(markerImg);
            using var decoded = Cv2.ImDecode(bytes, ImreadModes.Color);
            if (decoded.Empty())
            {
                Console.Error.WriteLine($"[오류] 유효한 마커 이미지가 아닙니다: '{markerImg}'");
                return 1;
            }
            profile.PlayerAnchor.MarkerImagePath = Path.GetFullPath(markerImg);
            profile.PlayerAnchor.MarkerImageBase64 = Convert.ToBase64String(bytes);
            profile.PlayerAnchor.Mode = PlayerAnchorMode.ImageMarker;
        }

        MacroEventProfileManager.SaveToFile(Path.GetFullPath(profilePath), profile);
        Console.WriteLine($"[완료] 캐릭터 기준점 설정 저장: Mode={profile.PlayerAnchor.Mode}, Offset=({profile.PlayerAnchor.OffsetX},{profile.PlayerAnchor.OffsetY}), Fixed=({profile.PlayerAnchor.FixedX},{profile.PlayerAnchor.FixedY})");
        return 0;
    }

    private static int HandleTune(string[] args)
    {
        var valueOpts = new[] { "--event", "-e", "--stop-dist", "--y-tol", "--y-band", "--accuracy", "--timeout", "--preset", "--lock-on", "--inner-core", "--flip", "--unstuck" };
        var positional = GetPositionalArgs(args, valueOpts);
        if (positional.Count < 1)
        {
            Console.Error.WriteLine("[오류] 사용법: rpgmacro tune <profile.json> [--stop-dist N] [--y-tol N] [--accuracy N] ...");
            return 2;
        }

        string profilePath = positional[0];
        if (!File.Exists(profilePath))
        {
            Console.Error.WriteLine($"[오류] 프로필 파일을 찾을 수 없습니다: '{profilePath}'");
            return 2;
        }

        var profile = MacroEventProfileManager.LoadFromString(File.ReadAllText(profilePath, Encoding.UTF8));
        if (profile == null)
        {
            Console.Error.WriteLine("[오류] 프로필을 불러올 수 없습니다.");
            return 1;
        }

        int? stopDist = int.TryParse(GetOptionValue(args, "--stop-dist"), out int sd) ? sd : null;
        int? yTol = int.TryParse(GetOptionValue(args, "--y-tol"), out int yt) ? yt : null;
        bool? yBand = ParseBoolOption(GetOptionValue(args, "--y-band"));
        double? acc = double.TryParse(GetOptionValue(args, "--accuracy"), out double ac) ? ac : null;
        int? timeout = int.TryParse(GetOptionValue(args, "--timeout"), out int tm) ? tm : null;
        bool? lockOn = ParseBoolOption(GetOptionValue(args, "--lock-on"));
        bool? innerCore = ParseBoolOption(GetOptionValue(args, "--inner-core"));
        bool? flip = ParseBoolOption(GetOptionValue(args, "--flip"));
        string? unstuck = GetOptionValue(args, "--unstuck");
        string? eventFilter = GetOptionValue(args, "--event", "-e");

        TrackingMovementPreset? preset = null;
        string? presetStr = GetOptionValue(args, "--preset");
        if (!string.IsNullOrWhiteSpace(presetStr))
        {
            preset = presetStr.Trim().ToLowerInvariant() switch
            {
                "4way" or "topdown4way" => TrackingMovementPreset.TopDown4Way,
                "8way" or "topdown8way" => TrackingMovementPreset.TopDown8Way,
                "mouse" or "mousemove" => TrackingMovementPreset.MouseMove,
                _ => TrackingMovementPreset.SideScroller2D
            };
        }

        var (ok, msg) = ProfileInspectorService.TuneTrackingAction(
            profile,
            eventNameFilter: eventFilter,
            stopDistancePx: stopDist,
            verticalTolerancePx: yTol,
            restrictVerticalBand: yBand,
            accuracyPercent: acc,
            maxDurationMs: timeout,
            preset: preset,
            enableTargetLockOn: lockOn,
            ignoreBackgroundEdges: innerCore,
            allowFlipHorizontal: flip,
            unstuckKey: unstuck
        );

        if (!ok)
        {
            Console.Error.WriteLine($"[오류] {msg}");
            return 1;
        }

        MacroEventProfileManager.SaveToFile(Path.GetFullPath(profilePath), profile);
        Console.WriteLine($"[완료] {msg}");
        return 0;
    }

    private static int HandleSchema(string[] args)
    {
        var schemaObj = new
        {
            version = VersionInfo.CurrentVersion,
            rootModel = "MacroEventProfile",
            presets = ProfileInspectorService.AvailablePresets,
            enums = new
            {
                TriggerType = Enum.GetNames(typeof(TriggerType)),
                ActionType = Enum.GetNames(typeof(ActionType)),
                KeyStrokeMode = Enum.GetNames(typeof(KeyStrokeMode)),
                MouseStrokeMode = Enum.GetNames(typeof(MouseStrokeMode)),
                MouseButtonType = Enum.GetNames(typeof(MouseButtonType)),
                MouseTargetMode = Enum.GetNames(typeof(MouseTargetMode)),
                PlayerAnchorMode = Enum.GetNames(typeof(PlayerAnchorMode)),
                TrackingMovementPreset = Enum.GetNames(typeof(TrackingMovementPreset)),
                ComparisonOperator = Enum.GetNames(typeof(ComparisonOperator)),
                VariableOperator = Enum.GetNames(typeof(VariableOperator)),
                VariableComparison = Enum.GetNames(typeof(VariableComparison))
            },
            runtimeBlackboardVariables = new[] { "_last_target_x", "_last_target_y", "_last_target_dist" }
        };

        Console.WriteLine(JsonSerializer.Serialize(schemaObj, JsonOutOptions));
        return 0;
    }

    private static int HandleTest()
    {
        bool ok = SelfTestRunner.RunAllTests();
        return ok ? 0 : 1;
    }

    private static bool? ParseBoolOption(string? val)
    {
        if (string.IsNullOrWhiteSpace(val)) return null;
        string s = val.Trim().ToLowerInvariant();
        if (s is "true" or "on" or "1" or "yes") return true;
        if (s is "false" or "off" or "0" or "no") return false;
        return null;
    }

    private static List<string> GetPositionalArgs(string[] args, params string[] optionsWithValues)
    {
        var result = new List<string>();
        for (int i = 0; i < args.Length; i++)
        {
            if (optionsWithValues.Any(o => args[i].Equals(o, StringComparison.OrdinalIgnoreCase)))
            {
                i++; // skip option value
                continue;
            }
            if (args[i].StartsWith("-")) continue;
            result.Add(args[i]);
        }
        return result;
    }

    private static bool HasFlag(string[] args, params string[] flags) =>
        args.Any(a => flags.Any(f => a.Equals(f, StringComparison.OrdinalIgnoreCase)));

    private static string? GetOptionValue(string[] args, params string[] names)
    {
        for (int i = 0; i < args.Length - 1; i++)
        {
            if (names.Any(n => args[i].Equals(n, StringComparison.OrdinalIgnoreCase)))
            {
                return args[i + 1];
            }
        }
        return null;
    }
}
