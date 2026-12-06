---
name: rpgmacro-cli
description: >-
  RPG Macro Studio CLI(rpgmacro) 전용 에이전트 스킬.
  사용자가 매크로 행동 알고리즘(FSM/상태 머신)을 JSON 프로필로 설계하거나,
  스크린샷·목표 이미지를 주입(add-target / set-anchor)하고, 오프라인/실시간 비전 스캔(scan --json)으로
  사거리·정확도·같은 층(Y축) 필터를 자동 튜닝(tune) 및 검증(inspect / run --dry-run)하고자 할 때 활성화합니다.
---

# RPG Macro Studio CLI (`rpgmacro`) 에이전트 가이드

이 스킬은 AI 에이전트가 C# 소스 코드를 매번 탐색하지 않고도 **`rpgmacro` CLI와 `MacroEventProfile` JSON 스키마를 즉시 조작하여 행동 알고리즘을 설계·검증·튜닝**할 수 있도록 핵심 계약과 폐루프 워크플로우를 제공합니다.

---

## 1. CLI 바이너리 위치 확인 순서

프로젝트 빌드 또는 배포 폴더에서 아래 순서로 `rpgmacro.exe`를 찾습니다:
1. 배포 폴더 래퍼: `..\RpgMacroStudio_Dist\rpgmacro.cmd` (또는 `..\RpgMacroStudio_Dist\data\rpgmacro.exe`)
2. 로컬 Release 빌드: `src\RpgMacroStudio.Cli\bin\Release\net8.0-windows\rpgmacro.exe`
3. 미빌드 시 빌드: `dotnet build src\RpgMacroStudio.Cli\RpgMacroStudio.Cli.csproj -c Release`

---

## 2. 표준 폐루프(Closed-Loop) 행동 알고리즘 설계 워크플로우

사용자가 원하는 자동화 시나리오와 스크린샷/대상 이미지를 제공하면 아래 6단계로 완결합니다:

```text
1. 초안 생성 : rpgmacro init tracking -o profile.json (또는 JSON 직접 작성)
2. 기준점 설정: rpgmacro set-anchor profile.json --mode center|marker|fixed [...]
3. 목표 주입  : rpgmacro add-target profile.json monster.png --name Target1
4. 정적 검증  : rpgmacro inspect profile.json --json   (Errors == 0 확인)
5. 비전 튜닝  : rpgmacro scan profile.json --image screen.png --json
                ➔ 유사도/거리/Y축 필터 결과를 확인하고 rpgmacro tune으로 보정 후 재스캔
6. 드라이런   : rpgmacro run profile.json --dry-run    (최종 실행 가능성 확인)
```

---

## 3. CLI 커맨드 레퍼런스

| 명령어 | 설명 |
| :--- | :--- |
| `rpgmacro init <preset> [-o out.json] [--lang ko\|en]` | 6대 프리셋(`hunting`, `buff`, `fishing`, `roundtrip`, `loop`, `tracking`) 생성 |
| `rpgmacro add-target <profile.json> <img.png> [--event <이름>] [--name <라벨>] [--replace]` | 목표 이미지를 디코드 검증 후 Base64로 프로필의 `MoveUntilReached` 액션에 자동 임베딩 |
| `rpgmacro set-anchor <profile.json> --mode <center\|marker\|fixed> [--image marker.png] [--offset-x N] [--offset-y N] [--x N] [--y N] [--accuracy N]` | 프로필 공통 내 캐릭터 기준점 설정 (`marker` 모드 시 이미지 자동 Base64 임베딩) |
| `rpgmacro tune <profile.json> [--event <이름>] [--stop-dist N] [--y-tol N] [--y-band on\|off] [--accuracy N] [--timeout N] [--preset 2d\|4way\|8way\|mouse] [--lock-on on\|off] [--inner-core on\|off] [--flip on\|off] [--unstuck Key]` | `MoveUntilReached` 추적 파라미터 일괄 조정 |
| `rpgmacro inspect <profile.json> [--json]` | 상태·이벤트 구조 요약 및 정적 유효성 검사 (오류 시 Exit Code 1) |
| `rpgmacro scan <profile.json> [--image screen.png] [--json]` | 화면(또는 오프라인 스크린샷)에서 기준점 및 모든 목표 후보(다중 NMS·같은 층 필터·거리·방향) 진단 |
| `rpgmacro run <profile.json> [--state <이름>] [--duration <초>] [--interval <ms>] [--dry-run]` | 헤드리스 매크로 실행 (`Ctrl+C` / `F12` 비상정지 시 물리 입력 자동 해제) |
| `rpgmacro schema` | 최신 지원 Enum 및 블랙보드 변수 JSON 스키마 출력 |
| `rpgmacro test` | 전체 코어 무인 자체 테스트 스위트 실행 |

---

## 4. `MacroEventProfile` 핵심 JSON 계약

`MacroEventProfileManager.LoadFromString`은 대소문자를 구분하지 않으며, 표준 JSON 스키마는 다음과 같습니다:

```json
{
  "ProfileName": "프로필 이름",
  "EmergencyStopKey": "F12",
  "CheckIntervalMs": 80,
  "States": ["Global", "추적 사냥", "순찰 탐색"],
  "InitialState": "추적 사냥",
  "PlayerAnchor": {
    "Mode": "ScreenCenter",
    "OffsetX": 0,
    "OffsetY": 0
  },
  "Variables": { "potion_count": 0 },
  "Events": [
    {
      "Name": "몬스터 추적 및 공격",
      "IsEnabled": true,
      "IsParallel": false,
      "StateTag": "추적 사냥",
      "Triggers": [
        { "Type": "Always" }
      ],
      "Actions": [
        {
          "Type": "MoveUntilReached",
          "Description": "목표까지 이동",
          "TrackingConfig": {
            "TargetTemplates": [],
            "AllowFlipHorizontal": true,
            "IgnoreBackgroundEdges": true,
            "EnableTargetLockOn": true,
            "LockOnRadiusPx": 180,
            "RestrictVerticalBand": true,
            "VerticalTolerancePx": 100,
            "AccuracyPercent": 82.0,
            "MovementPreset": "SideScroller2D",
            "KeyLeft": "Left",
            "KeyRight": "Right",
            "KeyUp": "Up",
            "KeyDown": "Down",
            "StopDistancePx": 90,
            "MaxDurationMs": 3000,
            "TargetLostGraceMs": 300,
            "StuckCheckMs": 1000,
            "UnstuckKey": "Space",
            "OnReachedState": null,
            "OnFailedState": "순찰 탐색",
            "AbortEventOnFailed": true
          }
        },
        {
          "Type": "KeyPress",
          "KeyMode": "KeyDownUp",
          "Key": "D1",
          "HoldTimeMs": 40,
          "PostDelayMs": 250,
          "Description": "공격 [D1]"
        }
      ]
    }
  ]
}
```

### 주요 열거형(Enum) 요약
* **TriggerType**: `Always`, `VisionDetection`, `GaugeBar`, `ImageDetection`, `TimerInterval`, `VariableCheck`
* **ActionType**: `KeyPress`, `Wait`, `MouseClick`, `VariableControl`, `ChangeState`, `MoveUntilReached`
* **KeyStrokeMode**: `KeyDownUp`, `KeyDown`, `KeyUp`
* **MouseStrokeMode**: `MouseDownUp`, `MouseDown`, `MouseUp`
* **PlayerAnchorMode**: `ScreenCenter`, `ImageMarker`, `FixedCoordinate`
* **TrackingMovementPreset**: `SideScroller2D`, `TopDown4Way`, `TopDown8Way`, `MouseMove`
* **런타임 자동 블랙보드 변수**: `_last_target_x`, `_last_target_y`, `_last_target_dist`

---

## 5. 비전 튜닝 가이드라인 (에이전트 체크리스트)

1. `rpgmacro scan --image screen.png --json` 실행 결과 `primaryFound: false`인 경우:
   - `filteredByYBand > 0`이면 같은 층 허용 높이(`--y-tol`)를 높이거나 `--y-band off`를 검토합니다.
   - `totalCandidates == 0`이면 `--accuracy`를 5% 단위로 낮추거나 `--inner-core on` / `--flip on`을 확인합니다.
2. `isReached`가 의도한 사거리와 다르면 `distancePx`를 확인한 뒤 `rpgmacro tune --stop-dist <값>`으로 조정하고 재스캔합니다.
3. 모든 수정이 끝나면 반드시 `rpgmacro inspect <profile.json> --json`과 `rpgmacro run <profile.json> --dry-run`이 모두 Exit Code `0`인지 확인합니다.
