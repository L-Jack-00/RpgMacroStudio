using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using RpgMacroHarness.Vision;

namespace RpgMacroHarness.Data;

public record ProfileValidationReport(
    bool IsValid,
    List<string> Errors,
    List<string> Warnings,
    int StateCount,
    int EventCount,
    int EnabledEventCount,
    int ActionCount
);

/// <summary>
/// 프로필 유효성 정적 검증 및 CLI/GUI 공용 프리셋 생성을 담당하는 코어 서비스입니다.
/// </summary>
public static class ProfileInspectorService
{
    public static readonly string[] AvailablePresets =
        { "hunting", "buff", "fishing", "roundtrip", "loop", "tracking" };

    /// <summary>
    /// 프로필의 상태 참조 무결성, 누락 이미지, 빈 추적 템플릿 등을 사전 점검합니다.
    /// </summary>
    public static ProfileValidationReport ValidateProfile(MacroEventProfile? profile)
    {
        var errors = new List<string>();
        var warnings = new List<string>();

        if (profile == null)
        {
            errors.Add("프로필 객체가 비어 있습니다.");
            return new ProfileValidationReport(false, errors, warnings, 0, 0, 0, 0);
        }

        var states = profile.States ?? new List<string>();
        var events = profile.Events ?? new List<MacroEvent>();

        if (states.Count == 0)
        {
            errors.Add("등록된 상태(States)가 0개입니다.");
        }
        else if (!string.IsNullOrWhiteSpace(profile.InitialState) && !states.Contains(profile.InitialState))
        {
            errors.Add($"시작 상태 '{profile.InitialState}'가 상태 목록에 존재하지 않습니다.");
        }

        if (profile.CheckIntervalMs < 10)
        {
            warnings.Add($"루프 점검 주기({profile.CheckIntervalMs}ms)가 매우 짧습니다. 20ms 이상 권장합니다.");
        }

        int enabledCount = events.Count(e => e.IsEnabled);
        int actionCount = events.Sum(e => e.Actions?.Count ?? 0);

        if (events.Count == 0)
        {
            warnings.Add("등록된 이벤트가 없습니다.");
        }
        else if (enabledCount == 0)
        {
            warnings.Add("활성화된 이벤트가 0개입니다.");
        }

        if (profile.PlayerAnchor?.Mode == PlayerAnchorMode.ImageMarker &&
            string.IsNullOrWhiteSpace(profile.PlayerAnchor.MarkerImageBase64) &&
            (string.IsNullOrWhiteSpace(profile.PlayerAnchor.MarkerImagePath) || !File.Exists(profile.PlayerAnchor.MarkerImagePath)))
        {
            warnings.Add("캐릭터 기준점이 ImageMarker 모드이나 유효한 마커 이미지가 설정되지 않았습니다 (화면 중앙으로 폴백됩니다).");
        }

        foreach (var evt in events)
        {
            if (!MacroEventProfile.IsGlobalState(evt.StateTag) && !states.Contains(evt.StateTag))
            {
                errors.Add($"이벤트 '{evt.Name}'의 소속 상태 '{evt.StateTag}'가 상태 목록에 없습니다.");
            }

            if (evt.Triggers == null || evt.Triggers.Count == 0)
            {
                warnings.Add($"이벤트 '{evt.Name}'에 발동 조건이 없습니다 (항상 참으로 평가됨).");
            }
            else
            {
                foreach (var tr in evt.Triggers)
                {
                    bool isImg = tr.Type == TriggerType.ImageDetection ||
                                 (tr.Type == TriggerType.VisionDetection && tr.VisionTarget == VisionTargetType.Image);
                    if (isImg && string.IsNullOrWhiteSpace(tr.ImageBase64) &&
                        (string.IsNullOrWhiteSpace(tr.ImagePath) || !File.Exists(tr.ImagePath)))
                    {
                        warnings.Add($"이벤트 '{evt.Name}'의 이미지 감지 조건에 유효한 이미지가 없습니다.");
                    }
                }
            }

            if (evt.Actions == null) continue;
            foreach (var act in evt.Actions)
            {
                if (act.Type == ActionType.ChangeState && !string.IsNullOrWhiteSpace(act.TargetState) && !states.Contains(act.TargetState))
                {
                    errors.Add($"이벤트 '{evt.Name}'의 상태 전환 대상 '{act.TargetState}'가 존재하지 않습니다.");
                }
                else if (act.Type == ActionType.MoveUntilReached)
                {
                    var trk = act.TrackingConfig;
                    if (trk == null || trk.TargetTemplates == null || trk.TargetTemplates.Count == 0)
                    {
                        warnings.Add($"이벤트 '{evt.Name}'의 '목표까지 이동' 행동에 목표 이미지가 등록되지 않았습니다.");
                    }
                    else
                    {
                        if (!string.IsNullOrWhiteSpace(trk.OnReachedState) && !states.Contains(trk.OnReachedState))
                        {
                            errors.Add($"이벤트 '{evt.Name}'의 도달 전환 상태 '{trk.OnReachedState}'가 존재하지 않습니다.");
                        }
                        if (!string.IsNullOrWhiteSpace(trk.OnFailedState) && !states.Contains(trk.OnFailedState))
                        {
                            errors.Add($"이벤트 '{evt.Name}'의 실패 전환 상태 '{trk.OnFailedState}'가 존재하지 않습니다.");
                        }
                    }
                }
            }
        }

        return new ProfileValidationReport(
            IsValid: errors.Count == 0,
            Errors: errors,
            Warnings: warnings,
            StateCount: states.Count,
            EventCount: events.Count,
            EnabledEventCount: enabledCount,
            ActionCount: actionCount
        );
    }

    /// <summary>
    /// CLI `init` 및 자동 테스트에서 표준 프리셋 프로필을 즉시 생성합니다.
    /// </summary>
    public static MacroEventProfile? CreatePresetProfile(string presetName, bool ko = true)
    {
        if (string.IsNullOrWhiteSpace(presetName)) return null;
        string key = presetName.Trim().ToLowerInvariant();

        var profile = new MacroEventProfile
        {
            EmergencyStopKey = "F12",
            CheckIntervalMs = 100,
            PlayerAnchor = new PlayerAnchorConfig { Mode = PlayerAnchorMode.ScreenCenter }
        };
        profile.States.Clear();
        profile.Events.Clear();

        switch (key)
        {
            case "hunting":
            {
                string stHunt = ko ? "사냥 중" : "Hunting";
                profile.ProfileName = ko ? "기본 사냥 & 자동 물약 프로필" : "Hunting & Auto Potion Profile";
                profile.States.AddRange(new[] { "Global", stHunt });
                profile.InitialState = stHunt;

                var evtPotion = new MacroEvent
                {
                    Name = ko ? "체력 40% 미만 물약" : "Use Potion when HP < 40%",
                    StateTag = stHunt,
                    IsEnabled = true,
                    IsParallel = true,
                    Triggers = new List<MacroTrigger>
                    {
                        new MacroTrigger
                        {
                            Type = TriggerType.GaugeBar,
                            GaugeColor = GaugeColorType.RedHp,
                            ComparisonOp = ComparisonOperator.LessThan,
                            GaugeThresholdPercent = 40,
                            GaugeRoi = new RoiConfig { X = 100, Y = 50, Width = 200, Height = 20 }
                        }
                    },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction { Type = ActionType.KeyPress, Key = "D1", HoldTimeMs = 35, PostDelayMs = 250, Description = ko ? "물약 키 [D1]" : "Potion [D1]" }
                    }
                };
                var evtAtk = new MacroEvent
                {
                    Name = ko ? "기본 공격 루프" : "Routine Attack Loop",
                    StateTag = stHunt,
                    IsEnabled = true,
                    IsParallel = false,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.Always } },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction { Type = ActionType.KeyPress, Key = "Space", HoldTimeMs = 35, PostDelayMs = 300, Description = ko ? "공격 [Space]" : "Attack [Space]" }
                    }
                };
                profile.Events.Add(evtPotion);
                profile.Events.Add(evtAtk);
                break;
            }

            case "buff":
            {
                string stCombat = ko ? "전투 모드" : "Combat";
                profile.ProfileName = ko ? "주기적 버프 스킬 유지 프로필" : "Periodic Buff Keeper Profile";
                profile.States.AddRange(new[] { "Global", stCombat });
                profile.InitialState = stCombat;
                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "15초마다 버프 갱신" : "Refresh Buff every 15s",
                    StateTag = stCombat,
                    IsParallel = true,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.TimerInterval, IntervalMs = 15000 } },
                    Actions = new List<MacroAction> { new MacroAction { Type = ActionType.KeyPress, Key = "F1", HoldTimeMs = 40, PostDelayMs = 300, Description = ko ? "버프 [F1]" : "Buff [F1]" } }
                });
                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "기본 전투 루프" : "Basic Combat Loop",
                    StateTag = stCombat,
                    IsParallel = false,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.Always } },
                    Actions = new List<MacroAction> { new MacroAction { Type = ActionType.KeyPress, Key = "D1", HoldTimeMs = 35, PostDelayMs = 400, Description = ko ? "공격 [D1]" : "Attack [D1]" } }
                });
                break;
            }

            case "fishing":
            {
                string stFish = ko ? "낚시 중" : "Fishing";
                profile.ProfileName = ko ? "반응형 자동 낚시 프로필" : "Auto Fishing Profile";
                profile.States.AddRange(new[] { "Global", stFish });
                profile.InitialState = stFish;
                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "입질 감지 챔질" : "Hook on Alert",
                    StateTag = stFish,
                    IsParallel = false,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.ImageDetection, ImageAccuracyPercent = 85.0 } },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction { Type = ActionType.KeyPress, Key = "Space", HoldTimeMs = 40, PostDelayMs = 1500, Description = ko ? "챔질 [Space]" : "Hook [Space]" },
                        new MacroAction { Type = ActionType.KeyPress, Key = "Space", HoldTimeMs = 40, PostDelayMs = 500, Description = ko ? "재투척 [Space]" : "Recast [Space]" }
                    }
                });
                break;
            }

            case "roundtrip":
            {
                string stHunt = ko ? "사냥터" : "Hunting";
                string stTown = ko ? "마을" : "Town";
                profile.ProfileName = ko ? "사냥터-마을 왕복 프로필" : "Hunting-Town Roundtrip Profile";
                profile.States.AddRange(new[] { "Global", stHunt, stTown });
                profile.InitialState = stHunt;
                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "체력 20% 미만 마을 귀환" : "Return Town on HP < 20%",
                    StateTag = stHunt,
                    Triggers = new List<MacroTrigger>
                    {
                        new MacroTrigger
                        {
                            Type = TriggerType.GaugeBar,
                            GaugeColor = GaugeColorType.RedHp,
                            ComparisonOp = ComparisonOperator.LessThan,
                            GaugeThresholdPercent = 20,
                            GaugeRoi = new RoiConfig { X = 100, Y = 50, Width = 200, Height = 20 }
                        }
                    },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction { Type = ActionType.KeyPress, Key = "B", HoldTimeMs = 40, PostDelayMs = 1000, Description = ko ? "귀환 [B]" : "Return [B]" },
                        new MacroAction { Type = ActionType.ChangeState, TargetState = stTown, Description = ko ? $"상태 전이 ➔ [{stTown}]" : $"Change State ➔ [{stTown}]" }
                    }
                });
                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "마을 5초 휴식 후 출발" : "Rest 5s & Depart",
                    StateTag = stTown,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.TimerInterval, IntervalMs = 5000 } },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction { Type = ActionType.ChangeState, TargetState = stHunt, Description = ko ? $"상태 전이 ➔ [{stHunt}]" : $"Change State ➔ [{stHunt}]" }
                    }
                });
                break;
            }

            case "loop":
            {
                string stRep = ko ? "반복 실행" : "Repeating";
                profile.ProfileName = ko ? "단순 반복 키 입력 프로필" : "Simple Keystroke Loop Profile";
                profile.States.AddRange(new[] { "Global", stRep });
                profile.InitialState = stRep;
                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "키 [Space] 반복" : "Repeat [Space]",
                    StateTag = stRep,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.Always } },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction { Type = ActionType.KeyPress, Key = "Space", HoldTimeMs = 40, PostDelayMs = 500, Description = ko ? "키 입력 [Space]" : "Press [Space]" }
                    }
                });
                break;
            }

            case "tracking":
            {
                string stTrack = ko ? "추적 사냥" : "Track Hunting";
                string stPatrol = ko ? "순찰 탐색" : "Patrol Search";
                profile.ProfileName = ko ? "몬스터 추적 및 자동 공격 프로필" : "Monster Tracking & Auto Attack Profile";
                profile.States.AddRange(new[] { "Global", stTrack, stPatrol });
                profile.InitialState = stTrack;

                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "몬스터 접근 및 자동 공격" : "Approach Monster & Attack",
                    StateTag = stTrack,
                    IsParallel = false,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.Always } },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction
                        {
                            Type = ActionType.MoveUntilReached,
                            Description = ko ? "🎯 목표까지 이동 (2D좌우, 사거리 90px)" : "🎯 Move To Target (2D-LR, Range 90px)",
                            TrackingConfig = new TargetTrackingConfig
                            {
                                MovementPreset = TrackingMovementPreset.SideScroller2D,
                                StopDistancePx = 90,
                                VerticalTolerancePx = 100,
                                RestrictVerticalBand = true,
                                EnableTargetLockOn = true,
                                IgnoreBackgroundEdges = true,
                                AllowFlipHorizontal = true,
                                AccuracyPercent = 82.0,
                                MaxDurationMs = 3000,
                                UnstuckKey = "Space",
                                OnFailedState = stPatrol,
                                AbortEventOnFailed = true
                            }
                        },
                        new MacroAction
                        {
                            Type = ActionType.KeyPress,
                            Key = "D1",
                            HoldTimeMs = 40,
                            PostDelayMs = 250,
                            Description = ko ? "도달 완료! 공격 [D1]" : "Reached! Attack [D1]"
                        }
                    }
                });
                profile.Events.Add(new MacroEvent
                {
                    Name = ko ? "주변 순찰 후 재추적" : "Brief Patrol & Resume Tracking",
                    StateTag = stPatrol,
                    IsParallel = false,
                    Triggers = new List<MacroTrigger> { new MacroTrigger { Type = TriggerType.Always } },
                    Actions = new List<MacroAction>
                    {
                        new MacroAction { Type = ActionType.KeyPress, Key = "Right", HoldTimeMs = 450, PostDelayMs = 150, Description = ko ? "순찰 이동 [Right]" : "Patrol [Right]" },
                        new MacroAction { Type = ActionType.ChangeState, TargetState = stTrack, Description = ko ? $"상태 전이 ➔ [{stTrack}]" : $"Change State ➔ [{stTrack}]" }
                    }
                });
                break;
            }

            default:
                return null;
        }

        MacroLayoutEngine.ComputeSmartLayout(profile);
        return profile;
    }

    /// <summary>
    /// 프로필 내 대상 MoveUntilReached 액션에 이미지 파일(또는 바이트)을 Base64로 안전하게 임베딩합니다.
    /// </summary>
    public static (bool Success, string Message, int TemplateCount) AddTargetTemplate(
        MacroEventProfile profile,
        byte[] imageBytes,
        string templateName,
        string? imagePath = null,
        string? eventNameFilter = null,
        bool replaceExisting = false)
    {
        if (profile == null) return (false, "프로필이 비어 있습니다.", 0);
        if (imageBytes == null || imageBytes.Length == 0) return (false, "이미지 데이터가 비어 있습니다.", 0);

        using var decoded = OpenCvSharp.Cv2.ImDecode(imageBytes, OpenCvSharp.ImreadModes.Color);
        if (decoded.Empty())
        {
            return (false, "유효한 이미지 형식이 아닙니다 (PNG/JPG/BMP 필요).", 0);
        }

        var targetAction = FindTrackingAction(profile, eventNameFilter, out var ownerEvent);
        if (targetAction == null)
        {
            return (false, string.IsNullOrWhiteSpace(eventNameFilter)
                ? "프로필에 '목표까지 이동(MoveUntilReached)' 액션이 없습니다."
                : $"이벤트 '{eventNameFilter}'에서 '목표까지 이동(MoveUntilReached)' 액션을 찾을 수 없습니다.", 0);
        }

        targetAction.TrackingConfig ??= new TargetTrackingConfig();
        if (replaceExisting)
        {
            targetAction.TrackingConfig.TargetTemplates.Clear();
        }

        string safeName = string.IsNullOrWhiteSpace(templateName)
            ? $"target_{targetAction.TrackingConfig.TargetTemplates.Count + 1}"
            : templateName.Trim();

        targetAction.TrackingConfig.TargetTemplates.Add(new TargetTemplateItem
        {
            Name = safeName,
            ImagePath = imagePath,
            ImageBase64 = Convert.ToBase64String(imageBytes)
        });

        UpdateTrackingActionDescription(targetAction);
        return (true, $"이벤트 [{ownerEvent!.Name}]에 목표 이미지 '{safeName}' ({decoded.Width}x{decoded.Height})를 임베딩했습니다.", targetAction.TrackingConfig.TargetTemplates.Count);
    }

    /// <summary>
    /// 프로필 내 대상 MoveUntilReached 액션의 추적 파라미터를 일괄 패치합니다.
    /// </summary>
    public static (bool Success, string Message) TuneTrackingAction(
        MacroEventProfile profile,
        string? eventNameFilter = null,
        int? stopDistancePx = null,
        int? verticalTolerancePx = null,
        bool? restrictVerticalBand = null,
        double? accuracyPercent = null,
        int? maxDurationMs = null,
        TrackingMovementPreset? preset = null,
        bool? enableTargetLockOn = null,
        bool? ignoreBackgroundEdges = null,
        bool? allowFlipHorizontal = null,
        string? unstuckKey = null)
    {
        if (profile == null) return (false, "프로필이 비어 있습니다.");

        var targetAction = FindTrackingAction(profile, eventNameFilter, out var ownerEvent);
        if (targetAction == null)
        {
            return (false, string.IsNullOrWhiteSpace(eventNameFilter)
                ? "프로필에 '목표까지 이동(MoveUntilReached)' 액션이 없습니다."
                : $"이벤트 '{eventNameFilter}'에서 '목표까지 이동(MoveUntilReached)' 액션을 찾을 수 없습니다.");
        }

        var cfg = targetAction.TrackingConfig ??= new TargetTrackingConfig();
        var changes = new List<string>();

        if (stopDistancePx.HasValue)
        {
            cfg.StopDistancePx = Math.Clamp(stopDistancePx.Value, 10, 600);
            changes.Add($"StopDistancePx={cfg.StopDistancePx}");
        }
        if (verticalTolerancePx.HasValue)
        {
            cfg.VerticalTolerancePx = Math.Clamp(verticalTolerancePx.Value, 10, 600);
            changes.Add($"VerticalTolerancePx={cfg.VerticalTolerancePx}");
        }
        if (restrictVerticalBand.HasValue)
        {
            cfg.RestrictVerticalBand = restrictVerticalBand.Value;
            changes.Add($"RestrictVerticalBand={cfg.RestrictVerticalBand}");
        }
        if (accuracyPercent.HasValue)
        {
            cfg.AccuracyPercent = Math.Clamp(accuracyPercent.Value, 40.0, 100.0);
            changes.Add($"AccuracyPercent={cfg.AccuracyPercent:F1}");
        }
        if (maxDurationMs.HasValue)
        {
            cfg.MaxDurationMs = Math.Clamp(maxDurationMs.Value, 300, 60000);
            changes.Add($"MaxDurationMs={cfg.MaxDurationMs}");
        }
        if (preset.HasValue)
        {
            cfg.MovementPreset = preset.Value;
            changes.Add($"MovementPreset={cfg.MovementPreset}");
        }
        if (enableTargetLockOn.HasValue)
        {
            cfg.EnableTargetLockOn = enableTargetLockOn.Value;
            changes.Add($"EnableTargetLockOn={cfg.EnableTargetLockOn}");
        }
        if (ignoreBackgroundEdges.HasValue)
        {
            cfg.IgnoreBackgroundEdges = ignoreBackgroundEdges.Value;
            changes.Add($"IgnoreBackgroundEdges={cfg.IgnoreBackgroundEdges}");
        }
        if (allowFlipHorizontal.HasValue)
        {
            cfg.AllowFlipHorizontal = allowFlipHorizontal.Value;
            changes.Add($"AllowFlipHorizontal={cfg.AllowFlipHorizontal}");
        }
        if (unstuckKey != null)
        {
            cfg.UnstuckKey = unstuckKey;
            changes.Add($"UnstuckKey={cfg.UnstuckKey}");
        }

        if (changes.Count == 0)
        {
            return (false, "변경할 파라미터 옵션이 하나도 지정되지 않았습니다.");
        }

        UpdateTrackingActionDescription(targetAction);
        return (true, $"이벤트 [{ownerEvent!.Name}] 파라미터 갱신: {string.Join(", ", changes)}");
    }

    private static MacroAction? FindTrackingAction(MacroEventProfile profile, string? eventNameFilter, out MacroEvent? ownerEvent)
    {
        ownerEvent = null;
        foreach (var evt in profile.Events)
        {
            if (!string.IsNullOrWhiteSpace(eventNameFilter) &&
                !evt.Name.Equals(eventNameFilter, StringComparison.OrdinalIgnoreCase) &&
                !evt.Name.Contains(eventNameFilter, StringComparison.OrdinalIgnoreCase))
            {
                continue;
            }

            var act = evt.Actions.FirstOrDefault(a => a.Type == ActionType.MoveUntilReached);
            if (act != null)
            {
                ownerEvent = evt;
                return act;
            }
        }
        return null;
    }

    private static void UpdateTrackingActionDescription(MacroAction act)
    {
        var cfg = act.TrackingConfig;
        if (cfg == null) return;
        bool ko = Localization.IsKorean;
        string presetTag = cfg.MovementPreset switch
        {
            TrackingMovementPreset.TopDown4Way => ko ? "4방향" : "4-Way",
            TrackingMovementPreset.TopDown8Way => ko ? "8방향" : "8-Way",
            TrackingMovementPreset.MouseMove => ko ? "마우스" : "Mouse",
            _ => ko ? "2D좌우" : "2D-LR"
        };
        act.Description = ko
            ? $"🎯 목표까지 이동 ({presetTag}, 사거리 {cfg.StopDistancePx}px, 이미지 {cfg.TargetTemplates.Count}개)"
            : $"🎯 Move To Target ({presetTag}, Range {cfg.StopDistancePx}px, {cfg.TargetTemplates.Count} img)";
    }
}
