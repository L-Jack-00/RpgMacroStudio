# RPG Macro Studio CLI 가이드 (`rpgmacro`)

`rpgmacro`는 **RPG Macro Studio**의 핵심 런타임(`RpgMacroStudio.Core`)을 GUI 창 없이 터미널에서 직접 실행·검증·진단·튜닝할 수 있는 커맨드라인 인터페이스입니다.

* **동일 프로필 100% 호환**: GUI에서 만든 `.json` 프로필을 CLI로 바로 실행할 수 있고, CLI에서 생성·튜닝한 `.json` 프로필을 GUI의 핀 그래프·FSM 캔버스에서 그대로 열어 편집할 수 있습니다.
* **머신 리더블 출력(`--json`)**: 배치 스크립트, CI 검증, 외부 AI 에이전트(Antigravity 등)가 CLI 결과를 파싱해 행동 알고리즘을 자동으로 검증하고 파라미터를 미세조정할 수 있습니다.

---

## 1. 빠른 시작 (Quick Start)

배포 폴더(`RpgMacroStudio_Dist`)에서 PowerShell 또는 CMD를 열고 `rpgmacro.cmd`를 실행합니다.

```powershell
# 1. 버전 및 도움말 확인
.\rpgmacro.cmd --version
.\rpgmacro.cmd help

# 2. 추적 사냥 프리셋 프로필 생성
.\rpgmacro.cmd init tracking -o hunt.json

# 3. 목표 이미지 임베딩 (PNG/JPG/BMP 자동 Base64 내장)
.\rpgmacro.cmd add-target hunt.json .\monster.png --name MonsterA

# 4. 프로필 구조 및 유효성 검사
.\rpgmacro.cmd inspect hunt.json

# 5. 오프라인 스크린샷(또는 실시간 화면)으로 감지·사거리 진단
.\rpgmacro.cmd scan hunt.json --image .\screenshot.png --json

# 6. 진단 결과를 바탕으로 사거리·정확도·층간 허용치 미세조정
.\rpgmacro.cmd tune hunt.json --stop-dist 85 --y-tol 100 --accuracy 80

# 7. 드라이런 검증 후 실제 실행 (300초 후 자동 종료)
.\rpgmacro.cmd run hunt.json --dry-run
.\rpgmacro.cmd run hunt.json --duration 300
```

> 💡 **팁**: `RpgMacroStudio_Dist` 폴더를 Windows 사용자 `PATH` 환경 변수에 추가하면 어느 경로에서나 `rpgmacro`만으로 바로 실행할 수 있습니다.

---

## 2. 명령어 전체 레퍼런스

### `init` — 프리셋 프로필 생성
```powershell
rpgmacro init <template> [-o <output.json>] [--lang ko|en]
```
* **지원 템플릿**: `hunting`, `buff`, `fishing`, `roundtrip`, `loop`, `tracking`

### `add-target` — 목표 이미지 Base64 자동 임베딩
```powershell
rpgmacro add-target <profile.json> <image.png> [--event <이벤트명>] [--name <라벨>] [--replace]
```
* 이미지 파일을 OpenCV로 유효성 검증한 뒤 Base64로 인코딩하여 프로필의 `MoveUntilReached` 액션에 내장합니다.
* `--replace`를 지정하면 기존 목표 목록을 비우고 새 이미지로 교체합니다.

### `set-anchor` — 프로필 공통 캐릭터 기준점(Anchor) 설정
```powershell
rpgmacro set-anchor <profile.json> --mode <center|marker|fixed> [옵션]
```
* `--mode center`: 화면 중앙 고정 (`--offset-x`, `--offset-y` 보정 지원)
* `--mode marker --image <marker.png>`: 캐릭터 닉네임·HP바·미니맵 마커 이미지 추적 (`--accuracy` 지원)
* `--mode fixed --x <X> --y <Y>`: 고정 화면 좌표 지정

### `tune` — 시각 추적 파라미터 일괄 미세조정
```powershell
rpgmacro tune <profile.json> [옵션]
```
| 옵션 | 설명 |
| :--- | :--- |
| `--event <이름>` | 특정 이벤트의 추적 액션 지정 (생략 시 첫 번째 추적 액션 대상) |
| `--stop-dist <px>` | 도달 판정 사거리 (`10 ~ 600`) |
| `--y-tol <px>` | 2D 횡스크롤 같은 층 허용 높이 (`10 ~ 600`) |
| `--y-band <on\|off>` | 같은 층(Y축) 필터 활성화 여부 |
| `--accuracy <pct>` | 템플릿 매칭 일치 정확도 (`40 ~ 100`) |
| `--timeout <ms>` | 최대 추적 제한 시간 (`300 ~ 60000`) |
| `--preset <mode>` | 이동 방식 (`2d`, `4way`, `8way`, `mouse`) |
| `--lock-on <on\|off>` | 복수 몬스터 출현 시 타겟 고정(떨림 방지) |
| `--inner-core <on\|off>` | 배경 노이즈 완화(이미지 중심부 집중 매칭) |
| `--flip <on\|off>` | 좌우 반전 이미지 동시 감지 |
| `--unstuck <Key>` | 끼임 감지 시 보조 점프 키 (`Space`, `None` 등) |

### `inspect` — 정적 유효성 검증 및 구조 요약
```powershell
rpgmacro inspect <profile.json> [--json]
```
* 존재하지 않는 상태 전이, 누락된 이미지, 빈 추적 템플릿 등을 사전 점검합니다.
* 오류가 없으면 Exit Code `0`, 치명적 오류가 있으면 `1`을 반환합니다.

### `scan` — 실시간 화면 / 오프라인 스크린샷 비전 진단
```powershell
rpgmacro scan <profile.json> [--image <screenshot.png>] [--json]
```
* 실시간 화면 또는 지정한 스크린샷 파일(`--image`)을 분석해 캐릭터 기준점, 다중 감지 후보 수, Y축 필터로 제외된 후보 수, 최종 선택 대상의 거리·방향·유사도를 출력합니다.

### `run` — 헤드리스 실행 및 드라이런
```powershell
rpgmacro run <profile.json> [--state <시작상태>] [--duration <초>] [--interval <ms>] [--dry-run]
```
* `--dry-run`: OS 입력을 발생시키지 않고 실행 계획과 유효성만 점검합니다.
* 실행 중 `Ctrl+C` 또는 비상정지 단축키(`F12`) 입력 시 눌려 있던 모든 물리적 키보드/마우스 입력을 즉시 해제하고 안전하게 종료합니다.

### `schema` / `test`
```powershell
rpgmacro schema   # 최신 JSON Enum 스키마 및 블랙보드 변수 출력
rpgmacro test     # 전체 코어 무인 자체 테스트 스위트 실행
```

---

## 3. AI 에이전트(Antigravity 등) 연동 활용

프로젝트의 `.agents/skills/rpgmacro-cli/SKILL.md`에 CLI 규약과 폐루프 튜닝 절차가 정의되어 있습니다.
AI 에이전트에게 원하는 시나리오와 스크린샷/대상 이미지를 함께 제공하면 다음과 같은 자동 설계 루프로 프로필을 완성할 수 있습니다:

1. `init` 또는 JSON 작성으로 FSM 행동 알고리즘 초안 생성
2. `add-target` · `set-anchor`로 이미지 자동 Base64 임베딩
3. `scan --image screen.png --json`으로 실제 인식률·거리·같은 층 필터 검증
4. `tune`으로 사거리·정확도·허용 높이 자동 보정 후 재검증
5. `inspect --json` 및 `run --dry-run` 통과 확인 후 최종 JSON 전달
