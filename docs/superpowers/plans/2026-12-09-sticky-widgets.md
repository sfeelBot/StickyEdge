# StickyEdge Implementation Plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 오른쪽 가장자리에 숨었다가 호버로 나오고 클릭으로 고정되는 메모·체크리스트·시계 창들을 만든다.

**Architecture:** 창마다 `EdgeWindow`(투명 창, 안쪽 패널을 `TranslateTransform`으로 슬라이드)를 상속한다. 숨김/표시/고정 판단은 UI와 분리한 순수 클래스 `EdgeLogic`이 맡아 테스트한다. 상태는 `state.json` 하나에 저장한다.

**Tech Stack:** C# 12, WPF, `net9.0-windows`, xunit(테스트 프로젝트만), 트레이는 `System.Windows.Forms.NotifyIcon`.

**Spec:** `docs/superpowers/specs/2026-12-09-sticky-widgets-design.md`

## Global Constraints

- 위치: `E:\claude session\StickyEdge\` (앱), `E:\claude session\StickyEdge.Tests\` (테스트)
- 띠 너비 12px, 나오는 시간 약 250ms ease-out, 벗어난 뒤 약 300ms 후 숨김
- 주 모니터 오른쪽 가장자리만, `SystemParameters.WorkArea.Right` 기준
- 항상 위(`Topmost`), 작업 표시줄에 표시하지 않음(`ShowInTaskbar=false`)
- 저장 파일: `%AppData%\StickyEdge\state.json`, 스톱워치 기록은 저장하지 않음
- 추가 NuGet 패키지 금지(테스트의 xunit 제외)
- 위젯 플러그인 체계, 자동 실행, 동기화는 만들지 않음

## Review Focus

- `state.json`이 없거나 깨짐: 새 상태로 시작하고 깨진 파일은 `state.json.bad`로 보존
- 화면 배율 125%·150%: 띠가 화면 안에 12px(DIP)로 보임
- 작업 표시줄이 오른쪽에 있을 때: 창이 작업 표시줄을 가리지 않음
- 저장된 도시 ID가 이 PC에 없음: 그 도시를 건너뛰고 죽지 않음
- 창을 화면 밖으로 끌었음: Y 위치를 작업 영역 안으로 제한
- 두 번째 실행: 새 인스턴스가 뜨지 않고 종료
- 입력 중 마우스가 벗어남: 숨지 않음
- 절전 복귀 후 스톱워치: 경과 시간이 틀어지지 않음

---

### Task 1: 프로젝트 골격과 EdgeLogic

**Files:**
- Create: `StickyEdge/StickyEdge.csproj`, `StickyEdge/EdgeLogic.cs`
- Create: `StickyEdge.Tests/StickyEdge.Tests.csproj`, `StickyEdge.Tests/EdgeLogicTests.cs`

**Interfaces:**
- Produces: `enum EdgeMode { Hidden, Shown, Pinned }`
  `class EdgeLogic { EdgeMode Mode; bool TextFocused; void PointerEnter(); void PointerLeave(); void Click(); void TogglePin(); void SetTextFocus(bool); bool ShouldHide(); }`
  - `PointerLeave()`는 300ms 뒤 호출자가 `ShouldHide()`를 확인한다. true면 호출자가 숨긴다.

- [ ] **Step 1: 실패하는 테스트** (`EdgeLogicTests.cs`)
  - `Enter_ShowsFromHidden`: `PointerEnter()` 후 `Mode == Shown`
  - `Leave_Hides_WhenShown`: Enter, Leave 후 `ShouldHide() == true`
  - `Click_Pins`: Enter, Click 후 `Mode == Pinned`, Leave 후 `ShouldHide() == false`
  - `TogglePin_Unpins`: Pinned에서 `TogglePin()` 후 `Mode == Shown`
  - `TextFocus_BlocksHide`: Enter, `SetTextFocus(true)`, Leave 후 `ShouldHide() == false`
  - `ReEnter_CancelsHide`: Enter, Leave, Enter 후 `ShouldHide() == false`
- [ ] **Step 2:** `dotnet test StickyEdge.Tests` 실행. 빌드 실패(타입 없음) 확인.
- [ ] **Step 3:** csproj 두 개(`net9.0-windows`, `UseWPF`, `UseWindowsForms`)와 `EdgeLogic` 구현. 마우스가 안에 있는지는 내부 bool로 추적한다.
- [ ] **Step 4:** `dotnet test StickyEdge.Tests` 실행. 6개 통과 확인.

### Task 2: EdgeWindow (슬라이드 창)

**Files:**
- Create: `StickyEdge/EdgeWindow.cs`, `StickyEdge/Theme.xaml`

**Interfaces:**
- Consumes: `EdgeLogic`
- Produces: `abstract class EdgeWindow : Window` — 생성자 `EdgeWindow(double width, double y)`; 속성 `FrameworkElement Panel`(슬라이드되는 안쪽 패널), `bool Pinned`, `double Y`; 이벤트 `StateChanged`(위치·고정 변경 시, 저장용).

- [ ] **Step 1:** 투명 창(`AllowsTransparency`, `WindowStyle=None`, `Topmost`, `ShowInTaskbar=false`)을 `WorkArea.Right - width`에 두고, `Panel`의 `TranslateTransform.X`를 `width - 12`(숨김)와 0(표시) 사이에서 `CubicEase` EaseOut 250ms로 애니메이션한다. 숨김 상태에서도 띠 12px은 알파가 0이 아니게 칠한다.
- [ ] **Step 2:** `MouseEnter/Leave/PreviewMouseDown`을 `EdgeLogic`에 연결하고 Leave는 `DispatcherTimer` 300ms 후 `ShouldHide()` 확인. 제목 줄 드래그는 Y만 변경하고 `WorkArea` 안으로 제한한다(Review Focus: 화면 밖).
- [ ] **Step 3:** 빈 패널로 임시 창을 띄워 `dotnet run` 실행. 띠가 보이고, 호버로 나오고, 벗어나면 숨고, 클릭하면 고정되는지 눈으로 확인한다.

### Task 3: 저장소

**Files:**
- Create: `StickyEdge/State.cs`, `StickyEdge/Store.cs`, `StickyEdge.Tests/StoreTests.cs`

**Interfaces:**
- Produces: `record NoteData(string Id, string Kind /*"text"|"check"*/, string Text, List<CheckItem> Items, string Color, double Y, bool Pinned)`, `record CheckItem(string Text, bool Done)`, `record ClockData(double Y, bool Pinned, bool Enabled, List<string> ZoneIds)`, `class AppState { List<NoteData> Notes; ClockData Clock; }`
  `class Store(string path) { AppState Load(); void Save(AppState s); }`

- [ ] **Step 1: 실패하는 테스트**
  - `RoundTrip`: 저장 후 불러온 값이 같음
  - `Missing_ReturnsEmpty`: 파일 없음 → 빈 `AppState`
  - `Corrupt_BacksUp`: 깨진 JSON → 빈 `AppState`, `state.json.bad` 생성
- [ ] **Step 2:** 실패 확인. **Step 3:** `System.Text.Json`으로 구현. 쓰기는 임시 파일에 쓴 뒤 교체한다(데이터 손실 방지). **Step 4:** 통과 확인.

### Task 4: 글 메모, 체크리스트, 트레이, 앱 시작

**Files:**
- Create: `StickyEdge/TextNoteWindow.xaml(.cs)`, `StickyEdge/ChecklistWindow.xaml(.cs)`, `StickyEdge/App.xaml(.cs)`

**Interfaces:**
- Consumes: `EdgeWindow`, `Store`, `NoteData`
- Produces: `App.AddNote(string kind)`, `App.RemoveNote(string id)`, `App.SaveSoon()`(편집 500ms 후 디바운스 저장), 종료 시 즉시 저장

- [ ] **Step 1:** 글 메모: `TextBox`(입력 중 포커스는 `EdgeLogic.SetTextFocus`), 색 버튼, 핀 버튼, 삭제 버튼(확인 `MessageBox` 후 삭제).
- [ ] **Step 2:** 체크리스트: 항목 추가(Enter), 체크박스, 항목 삭제. 나머지는 글 메모와 같다.
- [ ] **Step 3:** `App`: 시작 시 `Store.Load()`로 창 복원, 단일 인스턴스(`Mutex`, Review Focus), 트레이 메뉴(새 글 메모, 새 체크리스트, 시계 켜기/끄기, 종료). 새 창의 처음 Y는 기존 띠와 겹치지 않게 한 칸(약 120px)씩 아래로 배치한다.
- [ ] **Step 4:** 실행해 메모 두 종류를 만들고 입력한 뒤 종료·재실행해서 내용·색·위치·고정 상태가 유지되는지 확인한다.

### Task 5: 시계 위젯 (세계 시계 + 스톱워치)

**Files:**
- Create: `StickyEdge/ClockLogic.cs`, `StickyEdge/ClockWindow.xaml(.cs)`, `StickyEdge.Tests/ClockLogicTests.cs`

**Interfaces:**
- Consumes: `EdgeWindow`, `ClockData`
- Produces: `static class WorldClock { static DateTime? Now(string zoneId, DateTime utc); }` (없는 ID면 null), `class StopwatchModel { TimeSpan Elapsed; bool Running; void Start(); void Stop(); void Reset(); }` — 내부에 `System.Diagnostics.Stopwatch` 사용

- [ ] **Step 1: 실패하는 테스트**
  - `Now_Tokyo`: UTC 2026-01-01 00:00 → `"Tokyo Standard Time"` 09:00
  - `Now_DstAware`: UTC 2026-07-01 12:00 → `"Eastern Standard Time"` 08:00
  - `Now_UnknownId_ReturnsNull`
  - `Stopwatch_StartStopReset`: Start 후 `Running`, Stop 후 `!Running`, Reset 후 `Elapsed == TimeSpan.Zero`
- [ ] **Step 2:** 실패 확인. **Step 3:** `TimeZoneInfo.FindSystemTimeZoneById`와 `ConvertTimeFromUtc`로 구현. **Step 4:** 통과 확인.
- [ ] **Step 5:** 창: 도시 목록(기본 서울·도쿄·뉴욕·런던), 도시 추가는 `TimeZoneInfo.GetSystemTimeZones()` 콤보박스, 삭제 버튼, 스톱워치 시작/정지/초기화. 화면 갱신은 `DispatcherTimer` 50ms이고 경과 시간은 `StopwatchModel`에서만 읽는다(Review Focus: 절전).
- [ ] **Step 6:** 실행해 시계가 초마다 갱신되고 스톱워치가 동작하며, 재실행 후 도시 목록이 유지되는지 확인한다.

### Task 6: 디자인 입히기

**Files:**
- Modify: `StickyEdge/Theme.xaml` 및 각 창 XAML

- [ ] **Step 1:** `ui-ux-pro-max:design-system`(또는 `ecc:liquid-glass-design`)으로 색·글꼴·모서리·그림자 토큰을 정해 `Theme.xaml`에 넣는다. 메모 색 5가지와 어두운 반투명 시계 패널을 포함한다.
- [ ] **Step 2:** `ecc:motion-foundations` 기준으로 슬라이드 이징·시간을 점검한다. 화면 배율 125%·150%에서 띠 12px이 보이는지 확인한다(Review Focus: 배율).
- [ ] **Step 3:** 실행해 스크린샷으로 확인한다.

### Task 7: 검토와 최종 확인

- [ ] **Step 1:** `ecc:csharp-reviewer` 에이전트로 전체 코드 검토 후 중요한 지적을 고친다.
- [ ] **Step 2:** `dotnet build -warnaserror`와 `dotnet test`가 모두 통과하는지 확인한다.
- [ ] **Step 3:** `ecc:windows-desktop-e2e` 또는 `run` 스킬로 실행해 확인한다: 띠 표시, 호버 나옴, 벗어나면 숨음, 클릭 고정, 재실행 후 메모 유지, 두 번째 실행이 바로 종료됨.
