# StickyEdge

화면 오른쪽 끝에 숨어 있다가, 마우스를 올리면 부드럽게 튀어나오는 Windows용 스티커 메모 앱입니다.
Always-on-top sticky notes for Windows that hide at the right screen edge and slide out on hover.

## 기능

- **글 메모 / 체크리스트** - 메모 한 장이 창 하나이고, 창마다 12px 색 띠가 화면 오른쪽 끝에 보입니다.
- **시계 위젯** - 세계 시계(기본: 서울·도쿄·뉴욕·런던, 도시 검색·추가·삭제 가능)와 스톱워치.
- **마우스를 올리면** 해당 창이 약 250ms 동안 부드럽게 나오고, 벗어나면 0.12초 뒤 0.15초 만에 빠르게 숨습니다.
- **클릭하면 고정**됩니다. 핀 버튼으로 해제합니다. 글(제목 포함)을 입력하는 중에는 숨지 않습니다.
- 항상 위에 표시되고, 작업 표시줄에는 나타나지 않습니다.
- **제목** - 메모 맨 위 칸에 제목을 쓸 수 있습니다(비어 있으면 "제목"이 흐리게 보임).
- **투명도** - 머리줄의 투명도 버튼을 누를 때마다 100 → 85 → 70 → 55 → 40%로 바뀝니다. 띠와 본문에 같이 적용됩니다.
- 머리줄의 빈 곳(왼쪽 손잡이 등)을 위아래로 끌어 띠의 높이를 옮길 수 있습니다.
- 메모 색 5가지. 제목·내용·색·위치·고정 상태·투명도는 자동 저장됩니다.

## 사용법

1. [Releases](https://github.com/sfeelBot/StickyEdge/releases/latest)에서 `StickyEdge-v0.1.0-win-x64.zip`을 받아 압축을 풀고 `StickyEdge.exe`를 실행합니다. .NET 설치는 필요 없습니다.
2. 처음 실행하면 아무 창도 없고 **트레이 아이콘**만 생깁니다. 보이지 않으면 작업 표시줄의 `^` 안쪽을 확인하세요.
3. 트레이 아이콘을 우클릭해 **새 글 메모**, **새 체크리스트**, **시계 위젯 켜기/끄기**, **종료**를 고릅니다.
4. 종료는 트레이 메뉴에서만 됩니다. Alt+F4로는 창이 닫히지 않습니다.

저장 위치: `%AppData%\StickyEdge\state.json`
(파일이 깨지면 `state.json.bad`로 보관하고 빈 상태로 시작합니다.)

## 빌드

.NET 9 SDK와 Windows가 필요합니다.

```powershell
dotnet build StickyEdge -c Release
dotnet run --project StickyEdge
dotnet test StickyEdge.Tests

# 단일 exe로 배포
dotnet publish StickyEdge -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

## v0.2 위젯

세계 시계, 스톱워치, 타이머는 각각 독립된 가장자리 창으로 사용할 수 있습니다. 트레이 메뉴에서 각 위젯을
개별적으로 켜고 끌 수 있으며, 창의 위치·고정·투명도는 위젯별로 저장됩니다. 투명도 버튼은 스트립과 본문에
같은 값(100/85/70/55/40%)을 적용합니다.

- 세계 시계: 검색창에 한글·영문 도시명이나 국가명을 입력해 시간대를 추가하고 현재 시간을 확인합니다. 부다페스트(헝가리)와 쿠알라룸푸르(말레이시아)도 검색할 수 있습니다.
- 스톱워치: 시작·일시정지·초기화를 제공하며 실행 시간은 저장하지 않습니다.
- 타이머: `분:초` 입력과 1분·5분·10분 빠른 설정을 지원합니다. 종료 시 알림음 세 번과 트레이 알림을 표시하고 창을 펼쳐 고정합니다. 실행 중인 타이머는 재실행 후 복원하지 않습니다.

## 알려진 제한

- 주 모니터의 오른쪽 가장자리에서만 동작합니다. 보조 모니터와 다른 가장자리는 지원하지 않습니다.
- 화면 배율 125%·150%에서는 직접 확인하지 못했습니다. 100%에서만 확인했습니다.
- 창을 많이 띄우면(작업 영역이 작을 때 5개 안팎) 띠가 겹칠 수 있습니다.
- 체크리스트에서 한글 입력 중 Enter 동작은 직접 테스트하지 못했습니다.
- 시작 시 자동 실행, 동기화, 서식 있는 글은 없습니다.

## 구조

| 파일 | 역할 |
|------|------|
| `EdgeLogic.cs` | 숨김·표시·고정 판단(화면과 분리, 테스트됨) |
| `EdgeWindow.cs` | 투명 창, 12px 띠, 슬라이드 애니메이션, 위치 드래그 |
| `NoteWindow.cs`, `TextNoteWindow`, `ChecklistWindow` | 메모 창 |
| `ClockWindow`, `ClockLogic.cs` | 세계 시계와 스톱워치 |
| `Store.cs`, `State.cs` | JSON 저장 |
| `Theme.xaml` | 디자인 토큰과 컨트롤 스타일 |

설계와 구현 계획은 [`docs/superpowers`](docs/superpowers)에 있습니다.
