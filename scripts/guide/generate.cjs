const path = require("node:path");
const fs = require("node:fs/promises");
const PptxGenJS = require("pptxgenjs");
const JSZip = require("jszip");

const [version, destination] = process.argv.slice(2);
if (!/^v?\d+\.\d+\.\d+$/.test(version || "") || !destination) {
  throw new Error("Usage: node generate.cjs <version> <output.pptx>");
}
const tag = version.startsWith("v") ? version : "v" + version;
const deck = new PptxGenJS();
deck.layout = "LAYOUT_WIDE";
deck.title = "StickyEdge " + tag + " 사용법";
deck.subject = "Windows용 StickyEdge 사용 안내";
deck.author = "StickyEdge";
deck.lang = "ko-KR";
deck.theme = { headFontFace: "Malgun Gothic", bodyFontFace: "Malgun Gothic", lang: "ko-KR" };

const c = {
  paper: "F4F5EF", ink: "202923", muted: "49574F", border: "CAD2C6",
  dark: "202B25", darkCard: "303E35", pale: "C7D5C9", white: "FFFFFF",
  sage: "DCE9DB", green: "355844", gold: "EDD676", note: "FFF0B1",
  coral: "F4DFDA", blue: "DBE9EF",
};

function rect(s, x, y, w, h, fill, stroke = fill, round = false) {
  s.addShape(round ? deck.ShapeType.roundRect : deck.ShapeType.rect, {
    x, y, w, h, rectRadius: 0.12,
    fill: { color: fill }, line: { color: stroke, width: 0.7 },
  });
}
function text(s, value, x, y, w, h, options = {}) {
  s.addText(value, {
    x, y, w, h, fontFace: "Malgun Gothic", fontSize: 16, color: c.ink,
    valign: "mid", margin: 0, isTextBox: true, ...options,
  });
}
function line(s, x, y, w, color = c.border) {
  s.addShape(deck.ShapeType.line, { x, y, w, h: 0, line: { color, width: 1 } });
}
function header(section, title, subtitle) {
  const s = deck.addSlide({ masterName: "Guide", sectionTitle: section });
  text(s, title, 0.73, 0.62, 11.9, 0.57, { fontSize: 28, bold: true });
  text(s, subtitle, 0.75, 1.29, 11.85, 0.32, { fontSize: 14, color: c.muted });
  return s;
}
function label(s, value, x, y, w, fill = c.sage, ink = c.green) {
  rect(s, x, y, w, 0.35, fill, fill, true);
  text(s, value, x + 0.10, y + 0.01, w - 0.20, 0.33, { fontSize: 10.5, bold: true, color: ink, align: "center" });
}
function item(s, x, y, w, head, body) {
  text(s, head, x, y, w, 0.34, { fontSize: 16, bold: true });
  text(s, body, x, y + 0.46, w, 0.70, { fontSize: 13, color: c.muted, valign: "top" });
}
function card(s, x, y, w, h, fill = c.white) {
  rect(s, x, y, w, h, fill, c.border, true);
}
function keyrow(s, y, key, action, x = 0.98, width = 5.65) {
  line(s, x, y + 0.45, width);
  label(s, key, x, y + 0.02, 1.82);
  text(s, action, x + 1.99, y, width - 2.01, 0.40, { fontSize: 13 });
}
function noteSketch(s, x, y, w, h) {
  rect(s, x, y, w, h, c.note, c.note, true);
  rect(s, x - 0.12, y + 0.08, 0.14, 1.03, c.gold, c.gold, true);
  text(s, "프로젝트 메모", x + 0.24, y + 0.14, w - 1.84, 0.28, { fontSize: 13.5, bold: true });
  label(s, "85%", x + w - 1.40, y + 0.10, 0.71, "F8E7A2", c.ink);
  label(s, "×", x + w - 0.55, y + 0.10, 0.39, c.coral, "8A322D");
  line(s, x + 0.20, y + 0.58, w - 0.39, "D5BF6A");
  text(s, "회의 안건 정리", x + 0.24, y + 0.83, w - 0.48, 0.33, { fontSize: 14, bold: true });
  text(s, "필요한 순간에 화면 가장자리에서 펼칩니다.", x + 0.24, y + 1.31, w - 0.48, 0.53, { fontSize: 12, color: c.muted, valign: "top" });
}

deck.defineSlideMaster({
  title: "Guide",
  background: { color: c.paper },
  objects: [
    { line: { x: 0.75, y: 7.03, w: 11.83, h: 0, line: { color: c.border, width: 0.8 } } },
    { text: { text: "StickyEdge  /  " + tag, options: { x: 0.75, y: 7.10, w: 5.4, h: 0.22,
      fontFace: "Malgun Gothic", fontSize: 9.5, color: c.muted, margin: 0, isTextBox: true } } },
  ],
  slideNumber: { x: 12.08, y: 7.10, w: 0.49, h: 0.22, align: "right", fontFace: "Malgun Gothic", fontSize: 9.5, color: c.muted },
});
deck.addSection({ title: "시작하기" });
{
  const s = deck.addSlide({ sectionTitle: "시작하기" });
  s.background = { color: c.dark };
  label(s, "WINDOWS · " + tag, 0.76, 0.85, 2.05, c.gold, c.dark);
  text(s, "StickyEdge", 0.73, 1.54, 6.08, 1.06, { fontSize: 46, bold: true, color: c.white });
  text(s, "사용법", 0.78, 2.76, 5.0, 0.63, { fontSize: 28, color: c.white, bold: true });
  text(s, "메모, 체크리스트와 위젯을\n화면 가장자리에서 꺼내 쓰세요.", 0.78, 3.73, 5.0, 1.05, { fontSize: 18, color: c.pale, valign: "top" });
  line(s, 0.78, 6.23, 4.64, "718679");
  text(s, "Windows x64  ·  설치, 편집, 모아보기, 캡처, 동기화", 0.79, 6.48, 5.8, 0.43, { fontSize: 11, color: c.pale });
  rect(s, 7.03, 1.27, 5.45, 4.98, c.darkCard, "627669", true);
  rect(s, 7.28, 1.54, 4.95, 4.38, "26342C", "708476", true);
  noteSketch(s, 8.08, 2.39, 3.82, 2.28);
  text(s, "색 띠에 마우스를 올려 펼치기", 8.10, 5.33, 3.78, 0.30, { fontSize: 11.5, color: c.pale, align: "center" });
}
{
  const s = header("시작하기", "처음 실행하기", "ZIP을 푼 뒤 트레이 아이콘에서 메모를 시작합니다.");
  const steps = [
    ["ZIP 풀기", "Windows x64 배포 ZIP을 압축 해제하고 StickyEdge.exe를 실행합니다.", c.note],
    ["트레이 찾기", "작업 표시줄 오른쪽의 StickyEdge 아이콘을 찾습니다. 보이지 않으면 ^ 숨겨진 아이콘을 엽니다.", c.sage],
    ["첫 메모 만들기", "트레이를 우클릭해 새 글 메모 또는 새 체크리스트를 선택합니다. 종료도 같은 메뉴에 있습니다.", c.blue],
  ];
  steps.forEach(([title, description, color], i) => {
    const x = 0.75 + i * 4.0;
    card(s, x, 2.03, 3.82, 3.27, color);
    label(s, String(i + 1), x + 0.24, 2.37, 0.42, c.white, c.ink);
    text(s, title, x + 0.24, 2.96, 3.34, 0.47, { fontSize: 19, bold: true });
    text(s, description, x + 0.24, 3.65, 3.24, 1.24, { fontSize: 14, color: c.muted, valign: "top" });
  });
  text(s, "별도의 .NET 설치는 필요 없습니다. 새 버전은 직접 다운로드한 실행 파일을 열어 교체합니다.",
    0.78, 5.80, 11.8, 0.62, { fontSize: 14, color: c.muted });
}
{
  const s = header("시작하기", "화면 가장자리에서 조작하기", "메모와 위젯은 각자 놓은 모니터의 가장자리에서 펼쳐집니다.");
  card(s, 0.75, 1.95, 6.35, 4.64, c.dark);
  rect(s, 1.04, 2.29, 2.70, 3.72, c.darkCard, "7C9285", true);
  rect(s, 3.89, 2.29, 2.92, 3.72, c.darkCard, "7C9285", true);
  rect(s, 1.06, 3.38, 0.11, 0.80, c.gold, c.gold, true);
  rect(s, 6.67, 3.37, 0.12, 0.80, c.gold, c.gold, true);
  text(s, "왼쪽 가장자리", 1.25, 2.72, 2.10, 0.25, { fontSize: 13, color: c.pale });
  text(s, "오른쪽 가장자리", 4.10, 2.72, 2.32, 0.25, { fontSize: 13, color: c.pale });
  text(s, "→", 1.35, 3.46, 1.45, 0.47, { fontSize: 25, color: c.gold, bold: true });
  text(s, "←", 4.21, 3.46, 1.75, 0.47, { fontSize: 25, color: c.gold, align: "right", bold: true });
  text(s, "두 화면 사이로 이동하려면 머리줄을 드래그합니다.", 1.26, 5.28, 5.21, 0.35, { fontSize: 12, color: c.pale, align: "center" });
  item(s, 7.51, 2.09, 4.98, "펼치기와 고정", "기본은 마우스를 올려 펼치기입니다. 메모 모아보기 → 설정 → ‘클릭해야 열기’로 바꿀 수 있습니다. 자동 숨김은 그대로이며, 열린 채 두려면 핀 버튼을 누릅니다.");
  item(s, 7.51, 3.49, 4.98, "이동과 크기", "머리줄을 끌어 옮기고, 메모 아래쪽 모서리 손잡이를 끌어 크기를 바꿉니다. 화면 경계에서도 배경 틈 없이 맞춰집니다.");
  item(s, 7.51, 4.91, 4.98, "투명도와 우클릭", "숫자 버튼으로 투명도를 바꿉니다. 우클릭 메뉴 사용 중에는 메모가 접히지 않습니다.");
}
deck.addSection({ title: "메모 사용법" });
{
  const s = header("메모 사용법", "여러 메모를 선택해 한 번에 작업하기", "v0.5.0에서는 Shift·Ctrl로 고른 메모를 함께 열고, 복사하고, 삭제할 수 있습니다.");
  card(s, 0.75, 1.96, 5.78, 4.68);
  text(s, "메모 모아보기", 1.02, 2.28, 4.79, 0.38, { fontSize: 20, bold: true });
  rect(s, 1.02, 2.91, 5.24, 0.56, c.paper, c.border, true);
  text(s, "회의", 1.17, 2.98, 4.91, 0.40, { fontSize: 14, color: c.muted });
  [["프로젝트 회의", "선택 1", c.note], ["회의 전 확인할 항목", "선택 2", c.sage]].forEach(([title, state, color], i) => {
    const y = 3.69 + i * 0.70;
    rect(s, 1.02, y, 5.24, 0.55, color, color, true);
    text(s, title, 1.16, y + 0.06, 3.0, 0.43, { fontSize: 14, bold: true });
    text(s, state, 4.63, y + 0.06, 1.47, 0.43, { fontSize: 10.5, color: c.muted, align: "right" });
  });
  label(s, "열기", 5.28, 5.65, 0.98, c.green, c.white);
  [["Shift / Ctrl+클릭", "범위 또는 개별 다중 선택"], ["Del / Ctrl+D", "선택 메모 한 번에 삭제"], ["Ctrl+A", "보이는 메모 전체 선택"],
    ["Ctrl+C", "선택 메모 함께 복사"], ["Enter", "선택 메모 함께 열기"], ["Escape", "목록 선택 해제"]]
    .forEach(([key, action], i) => keyrow(s, 2.02 + i * 0.63, key, action, 6.89, 5.68));
  text(s, "검색 상자에서는 Del·Ctrl+A·Ctrl+C가 검색어 편집에 사용됩니다.", 6.92, 5.89, 5.50, 0.40, { fontSize: 12, color: c.muted });
}
{
  const s = header("메모 사용법", "서식, 자료 첨부, 내보내기", "글자 서식은 단축키로 적용하고, 이미지와 손글씨는 메모 머리줄 우클릭 메뉴에서 작업합니다.");
  card(s, 0.75, 1.97, 6.15, 4.67);
  text(s, "글 메모 서식", 1.00, 2.24, 5.44, 0.44, { fontSize: 19, bold: true });
  [["Ctrl+B", "굵게"], ["Ctrl+I", "기울임"], ["Ctrl+U", "밑줄"], ["Ctrl+T", "취소선"], ["Ctrl+Shift+L", "글머리 기호"]]
    .forEach(([key, action], i) => keyrow(s, 2.93 + 0.57 * i, key, action, 1.01, 5.52));
  text(s, "Shift+Enter로 줄을 바꿔도 글머리 위치를 저장합니다. 체크리스트는 Ctrl+B를 지원합니다.", 1.00, 5.90, 5.75, 0.55, { fontSize: 11.5, color: c.muted });
  card(s, 7.16, 1.97, 5.41, 4.67, c.sage);
  item(s, 7.45, 2.28, 4.79, "이미지", "파일에서 추가하거나 클립보드 이미지를 붙여넣습니다. 썸네일 클릭으로 크게 봅니다.");
  item(s, 7.45, 3.64, 4.79, "손글씨", "펜과 획 지우개로 편집한 뒤 저장합니다. 일반 공유 메모는 편집 창을 닫은 뒤 다음 동기화에서 변경 사항을 비교합니다.");
  item(s, 7.45, 4.98, 4.79, "복사와 공유", "이미지·손글씨·출처를 담아 HTML로 내보냅니다. 이미지 데이터가 빠진 첨부 파일은 건너뜁니다.");
}
{
  const s = header("메모 사용법", "창을 캡처하고 출처를 다시 찾기", "캡처할 창을 먼저 활성화한 뒤 전역 단축키를 누릅니다.");
  const rows = [
    ["Win+Alt+C", "활성 창 캡처", "보이는 창 영역을 이미지로 첨부하고 앱·창 제목을 기록합니다."],
    ["Win+Alt+N", "출처로 새 메모", "캡처 없이 열린 창의 출처만 담은 메모를 만듭니다."],
    ["Win+Alt+S", "출처 메모부터 보기", "메모 모아보기를 열고 지금 보고 있는 출처와 연결된 메모를 앞에 표시합니다."],
  ];
  rows.forEach(([key, title, description], i) => {
    const y = 1.98 + i * 1.27;
    card(s, 0.75, y, 11.83, 1.08, i === 0 ? c.blue : c.white);
    label(s, key, 1.02, y + 0.36, 2.15);
    text(s, title, 3.46, y + 0.22, 2.99, 0.57, { fontSize: 16, bold: true });
    text(s, description, 6.61, y + 0.20, 5.64, 0.62, { fontSize: 13, color: c.muted });
  });
  card(s, 0.75, 5.92, 11.83, 0.61, c.sage);
  text(s, "웹 주소가 자동으로 잡히지 않으면 머리줄 우클릭 → 출처 링크 편집에서 입력할 수 있습니다.",
    1.01, 6.06, 11.30, 0.32, { fontSize: 12.5, color: c.green });
}
deck.addSection({ title: "위젯과 설정" });
{
  const s = header("위젯과 설정", "세 가지 위젯 쓰기", "트레이 메뉴에서 각 위젯을 따로 켜거나 끕니다. 헤더의 ×로도 닫을 수 있습니다.");
  const widgets = [
    ["세계 시계", "09:41", "공백 없이 검색할 수 있습니다. ↑·↓로 도시를 고르고 Enter 또는 추가를 누릅니다. 검색어만 입력하면 첫 결과를 추가합니다.", c.blue],
    ["스톱워치", "00:12.64", "시작 → 일시정지 → 재개로 이어서 측정하거나 초기화합니다.", c.sage],
    ["타이머", "05:00", "1분·5분·10분 버튼이나 분:초 입력을 사용합니다. 00:01~99:59 사이의 올바른 시간을 입력한 뒤 시작합니다.", c.note],
  ];
  widgets.forEach(([title, display, description, color], i) => {
    const x = 0.75 + i * 4.00;
    card(s, x, 2.02, 3.82, 3.82, color);
    text(s, title, x + 0.23, 2.34, 3.32, 0.35, { fontSize: 17, bold: true });
    text(s, display, x + 0.23, 2.94, 3.34, 0.68, { fontSize: 34, fontFace: "Consolas", bold: true });
    text(s, description, x + 0.23, 4.00, 3.25, 1.04, { fontSize: 13.5, color: c.muted, valign: "top" });
  });
  text(s, "같은 시간대의 도시도 각각 추가할 수 있고 다시 열어도 도시 이름이 유지됩니다.\n타이머가 끝나면 소리와 트레이로 알립니다. 실행 중인 시간은 재실행 시 초기화됩니다.",
    0.77, 6.02, 11.85, 0.63, { fontSize: 12.5, color: c.muted });
}
{
  const s = header("위젯과 설정", "기본 폴더와 메모별 공유 폴더", "기본 폴더는 설정에서, 선택한 메모의 별도 폴더는 모아보기의 공유 폴더 메뉴에서 지정합니다.");
  card(s, 0.75, 1.98, 11.83, 2.50, c.sage);
  [[1.08, 2.95, "PC A"], [4.57, 4.18, "같은 공유 폴더"], [9.35, 2.86, "PC B"]].forEach(([x, w, value]) => {
    rect(s, x, 2.46, w, 0.69, c.white, c.border, true);
    text(s, value, x + 0.10, 2.56, w - 0.20, 0.44, { fontSize: 16, bold: true, align: "center" });
  });
  text(s, "↔", 4.08, 2.63, 0.40, 0.30, { fontSize: 17, color: c.green, bold: true, align: "center" });
  text(s, "↔", 8.85, 2.63, 0.40, 0.30, { fontSize: 17, color: c.green, bold: true, align: "center" });
  text(s, "메모 내용은 공유 폴더에서 주고받고, 폴더 경로·창 위치·열림 상태는 각각의 PC에 저장합니다.",
    1.07, 3.57, 11.17, 0.45, { fontSize: 13, color: c.green, align: "center" });
  item(s, 0.94, 4.84, 5.55, "선택 메모만 다른 폴더", "메모를 고른 뒤 공유 폴더에서 별도 폴더를 지정합니다. 카드에 폴더가 표시되고 ‘기본 폴더 사용’으로 되돌립니다.");
  item(s, 6.91, 4.84, 5.44, "안전한 이동과 장치별 설정", "새 폴더의 메모 사본을 확인한 뒤 이전 파일을 지웁니다. 다른 PC의 폴더 지정은 그대로 유지됩니다.");
}

{
  const s = header("위젯과 설정", "공유 메모 즉시 저장과 편집 표시", "‘지금 동기화’ 또는 기본 폴더 선택 후 동기화가 성공하면 완료 메시지가 뜹니다.");
  item(s, 0.94, 2.26, 11.18, "즉시 저장", "Ctrl+S로 즉시 저장하고 공유 메모를 동기화합니다. 로컬 저장에 실패하면 2초 간격으로 재시도하고, 실패가 이어지면 트레이에서 한 번 알립니다.");
  item(s, 0.94, 3.68, 11.18, "충돌이 나면 버전 선택", "양쪽 수정 또는 수정과 삭제가 겹치면 미리보기를 확인해 내 버전이나 폴더 버전을 고릅니다. Esc로 보류하고 Ctrl+S나 ‘지금 동기화’로 다시 열 수 있습니다.");
  item(s, 0.94, 5.10, 11.18, "편집 중인 사람 표시", "같은 공유 메모를 연 사람에게 ‘이름님이 편집 중’이 표시됩니다. Windows 사용자 이름을 공유 폴더의 presence 하위 폴더에 임시로 기록합니다.");
}

{
  const s = header("위젯과 설정", "개인, 공유, 공유+글자단위", "글자단위 공유 폴더를 쓰는 모든 참여자는 StickyEdge 1.0.0 이상을 사용하세요.");
  item(s, 0.94, 2.26, 11.18, "세 가지 저장 모드", "개인은 이 PC에 저장합니다. 공유는 메모 전체를 주고받습니다. 공유+글자단위는 글 메모의 제목과 본문을 글자 단위로 합칩니다. 체크리스트 항목은 목록 단위로 반영합니다.");
  item(s, 0.94, 3.68, 11.18, "글자단위 공유 켜기", "공유 폴더가 있는 메모 하나를 선택한 뒤 공유 폴더 메뉴에서 켭니다. 처음 불러온 뒤 편집할 수 있습니다. 원격 변경이 반영되면 해당 편집기의 실행 취소 기록이 지워집니다.");
  item(s, 0.94, 5.10, 11.18, "개인 복사본과 공유 폴더", "폴더를 바꾸기 전에 글자단위 공유를 끄면 이 PC에 새 개인 복사본이 생깁니다. 첫 참여 시 내용이 다른 경우에도 개인 복사본으로 남깁니다. 이전 버전에는 전환 전 공유본이 표시됩니다.");
}

{
  const s = header("위젯과 설정", "새 버전 알림과 자동 실행", "시작할 때와 실행 중 24시간마다 최신 버전을 확인합니다.");
  item(s, 0.94, 2.26, 11.18, "트레이에서 새 버전 받기", "새 버전마다 알림이 한 번 표시됩니다. 트레이 메뉴에서 ‘새 버전 vX 받기’를 누르면 GitHub 릴리스 페이지가 열립니다.");
  item(s, 0.94, 3.68, 11.18, "기존 위치에서 새 버전 시작", "다운로드한 EXE를 열고 교체를 승인합니다. 실행 중인 v0.5.0 이하에서 업데이트할 때는 트레이의 ‘종료’를 한 번 선택하고 ‘다시 시도’를 누르세요.");
  item(s, 0.94, 5.10, 5.38, "알림 설정과 전송 정보", "메모 모아보기 → 설정에서 ‘업데이트 알림’을 끌 수 있습니다. 버전 확인 시 api.github.com에는 앱 이름과 버전만 보냅니다.");
  item(s, 6.74, 5.10, 5.38, "Windows 시작 시 실행", "메모 모아보기 → 설정에서 켜면 로그인할 때 실행됩니다. Windows에서 끈 경우 앱 메뉴의 체크가 해제되며, 여기서 다시 켤 수 있습니다.");
}

async function writeGuide() {
  const data = await deck.write({ outputType: "nodebuffer" });
  const zip = await JSZip.loadAsync(data);
  // Omit directory entries for compatibility with cloud editors.
  for (const entry of Object.values(zip.files)) {
    if (entry.dir) delete zip.files[entry.name];
  }
  await fs.writeFile(path.resolve(destination), await zip.generateAsync({ type: "nodebuffer", compression: "DEFLATE" }));
}

writeGuide().catch(error => {
  console.error(error);
  process.exitCode = 1;
});
