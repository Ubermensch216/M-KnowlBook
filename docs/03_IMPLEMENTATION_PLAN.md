# Knowledge Book 구현 계획

작성일: 2026-11-30 · 관련 문서: [벤치마킹](01_BENCHMARK.md) · [기획서](02_PRODUCT_PLAN.md)

---

## 1. 기술 결정

| # | 결정 | 이유 | 버린 대안 |
|---|---|---|---|
| D1 | **.NET 10 + WPF**, Windows x64 | M-DeskCal의 AI·OCR·동기화·MCP 코드를 옮겨 쓸 수 있음. SDK 10.0.400 설치됨 | Electron/Tauri(재사용 불가), 웹 서비스(개인 자료 외부 보관) |
| D2 | **SQLite**가 원본, **Markdown 사본** 자동 생성 | 관계·이유·지은이·통계는 표가 적합. 사본으로 종속을 막음 | Markdown 원본(연결 속성 표현이 약함), 그래프 DB(이 규모에 과함) |
| D3 | **벡터 DB 없이** 메모리 전수 비교 | 카드 1만 장 × 1024차원 = 약 41MB | sqlite-vec, Qdrant |
| D4 | 로컬 임베딩 `bge-m3`(Ollama) | 설치돼 있고 한국어 지원, 48문장 1.9초 | 클라우드 임베딩(외부 전송) |
| D5 | 고성능 AI는 **선택 사항**, MCP → API 순서로 도입 | 앱이 AI 없이 동작해야 함. MCP는 API 키 없이 시작 가능 | API 필수 구조 |
| D6 | API 사용 시 **Claude Opus 5.5**(`claude-opus-5-5`), 공식 C# SDK `Anthropic` | 판정 품질이 창발의 병목(실측). 모델 이름은 설정값 | 소형 모델로 판정(AUC 0.503) |
| D7 | 글자 인식은 **Windows OCR** 먼저 | 오프라인, 재사용 코드 있음. 품질은 M0에서 측정 | Tesseract, 클라우드 OCR |
| D8 | 지도는 WPF Canvas로 **2단계 이웃만** | 전체 그래프는 만들지 않기로 함 | WebView2 + D3 |
| D9 | 휴대폰은 **사진 폴더 감시**로 시작 | 기존 클라우드 사진 동기화를 활용, 앱 개발 불필요 | 모바일 앱 |

---

## 2. 구조

```
M-KnowlBook/
├─ KnowlBook.slnx
├─ Directory.Build.props
├─ docs/
├─ src/
│  ├─ KnowlBook.Core     모델·규칙(성장, 통찰 자격, 관계), 엔진 순위 계산. 외부 의존 없음
│  ├─ KnowlBook.Data     SQLite, 마이그레이션, 저장소, FTS, Markdown 사본, 백업
│  ├─ KnowlBook.Ai       임베딩, LLM 클라이언트, 판정·원리·힌트, 근거 대조
│  ├─ KnowlBook.Books    카카오·알라딘 도서 조회
│  ├─ KnowlBook.Mcp      stdio MCP 서버(knowlbook-mcp)
│  └─ KnowlBook.App      WPF 화면, OCR, 단축키, 트레이
└─ tests/
   ├─ KnowlBook.Tests    단위·통합(가짜 LLM·도서 서버)
   └─ KnowlBook.Eval     골든셋 품질 측정(유추·충돌·OCR)
```

의존 방향: `App → Ai, Books, Data → Core` · `Mcp → Data → Core`. 창발 규칙은 `Core`에 두어 화면·DB·AI 없이 시험합니다.

### 재사용 자산 (M-DeskCal)

| 원본 | 쓰임 | 손볼 것 |
|---|---|---|
| `DeskCal.Data/Embeddings.cs`, `DeskCal.Ai/Semantic.cs` | 임베딩 저장·증분 갱신 | 한 카드에 **두 벡터**(본문, 원리)를 두도록 확장 |
| `DeskCal.Ai/Llm/*`, `EndpointPolicy.cs` | Ollama 클라이언트, 외부 주소 차단 | API 클라이언트 추가 |
| `DeskCal.App/Ocr.cs`, `Intent/OcrText.cs` | 책 사진 글자 인식 | 일정용 보정 규칙을 책 본문용으로 교체 |
| `DeskCal.Mcp/*`, `Data/McpChanges.cs` | 읽기 도구 + 쓰기 승인 대기열 | 도구 목록 전면 교체 |
| `DeskCal.Data/ContentLockStore.cs` | 내용 잠금 | 거의 그대로 |
| `DeskCal.Sync/Git*.cs` | Git 동기화(이후 단계) | 병합 로직이 달력 전용이라 다시 설계 |

공유 라이브러리로 묶지 않고 **복사해 고칩니다**(두 앱의 독립 배포 유지). 파일 역할과 머리말만 확인했으므로 옮기기 전에 정독합니다.

---

## 3. 데이터 설계

```sql
-- 책과 담기
books(id, isbn13, title, subtitle, authors, translators, publisher, pub_date, category, toc,
      cover_path, status, started_on, finished_on, changed_mind,   -- changed_mind: 이 책이 바꾼 내 생각
      graduated_at, no_cloud, created_at, updated_at)
excerpts(id, book_id, text, page, chapter, source, image_path, created_at)      -- source: typed|paste|ocr|import
thoughts(id, book_id, excerpt_id, kind, text, created_at)                       -- insight|question|objection|association|application

-- 지식
cards(id, kind, claim, body, principle, limits, relation_to_me, created_at, updated_at, archived_at)
                                                                                -- kind: claim|concept|method|scene
card_sources(card_id, excerpt_id, thought_id, book_id)                          -- 카드의 근거. 책 소속은 여기서만 판단
field_author(entity, entity_id, field, author, model, updated_at)               -- me|ai|ai_edited
revisions(id, entity, entity_id, field, old, new, reason, created_at)           -- 생각의 변화 기록

-- 연결과 창발
links(id, a_id, b_id, relation, reason, breaks_at, origin, created_at)          -- origin: manual|E1..E6
insights(id, kind, claim, body, novelty, created_at, updated_at)                -- novelty: 재료에 없던 것(필수)
insight_sources(insight_id, card_id)
suggestions(id, engine, a_id, b_id, score, features_json, shown_at, my_answer,
            ai_opened_at, outcome, reject_reason, decided_at)                   -- 엔진 실력 측정의 원자료
questions(id, text, position, active, created_at)                               -- 화두(활성 12개까지)
question_hits(question_id, entity, entity_id, score, verdict, created_at)

-- 체화
recall_items(id, entity, entity_id, prompt, fsrs_state, due_at, lapses)
recall_log(id, item_id, grade, answer, reviewed_at)
practices(id, entity, entity_id, if_text, then_text, check_on, status)
reflections(id, practice_id, result, what_changed, created_at)

-- 나의 책
chapters(id, title, position, outline, body, updated_at)
chapter_items(chapter_id, entity, entity_id, position)
issues(id, week_start, body, created_at)                                        -- 주간호

-- 기반
embeddings(entity, entity_id, aspect, model, dim, vec, content_hash)            -- aspect: body|principle
ai_calls(id, purpose, provider, model, input_tokens, output_tokens, cost_usd, sent_entities, created_at)
mcp_pending(...), mcp_audit(...), events(id, type, entity, entity_id, at), app_meta(...)
fts_cards, fts_excerpts                                                          -- FTS5 trigram + 2글자 이하는 LIKE
```

**앱이 지키는 규칙**(Core에서 검사하고 시험으로 고정)
- 통찰: 재료 카드들의 **서로 다른 책이 2권 이상**, `novelty` 필수
- 연결: `reason` 필수, 자기 연결·같은 관계의 중복 금지
- `my_answer`가 비어 있으면 `ai_opened_at`을 기록할 수 없음(내가 먼저)
- AI가 만든 글은 `field_author.author = 'ai'`로만 들어오고, 사람이 고쳐야 `ai_edited`
- 삭제는 휴지통(30일). 카드를 지워도 통찰의 문장은 남고 출처 자리에 "삭제된 카드"를 표시

---

## 4. 핵심 알고리즘

### 4.1 E2 유추
```
후보 = 서로 다른 책의 카드 쌍 중 원리 문장이 둘 다 있는 쌍
r_p  = 원리 벡터 유사도 순위 (a→b, b→a 중 더 나쁜 순위)      ← 서로가 서로를 뽑은 짝만
r_b  = 본문 벡터 유사도의 백분위 (1에 가까울수록 비슷한 주제)
통과 = r_p ≤ 10  그리고  r_b ≤ 0.7
점수 = 1/r_p × (1 − r_b) × 홀로_있는_책_가중
```
절대 점수(코사인 0.8 등)는 모델마다 다르므로 쓰지 않고 **순위와 백분위**만 씁니다. 10과 0.7은 출발값이며 M0·M3에서 조정합니다. 원리 문장이 같은 AI 문체로 쓰이면 무관한 짝도 가까워질 수 있어, 지은이(나/AI)별로 채택률을 따로 봅니다.

### 4.2 E4 다리
```
내가 승인한 연결에서 A–B, B–C는 있고 A–C는 없는 쌍 (A와 C의 책이 서로 다름)
점수 = Σ_B 1 / log2(1 + 차수(B))                    ← 어디에나 이어진 B는 감점
       × 관계 궁합(유추·적용·전제 > 지지·심화 > 사례)
```

### 4.3 하루 3판
엔진별 비중에 따라 뽑되 다음을 지킵니다: 첫 4주는 E1·E2·E4·E6(무작위)을 **같은 비중**으로 돌려 측정, 이후 채택률에 따라 조정(톰슨 샘플링), E6은 항상 15% 이상 유지, 화면에는 엔진을 숨겼다가 결정 후 공개.

### 4.4 고성능 AI 판정
- **카드 1장 + 후보 10장**을 한 번에 보내 목록으로 판정(쌍마다 호출하지 않음)
- 구조화 출력(`output_config.format`): 관계, 공통 원리, 유추가 깨지는 곳, 근거 구절(카드 id + 원문 일부), 확신도
- 구조화 출력과 API의 인용(citations) 기능은 함께 쓸 수 없으므로 **근거 구절을 앱이 원문과 글자 단위로 대조**하고, 없으면 그 판정을 버림
- 서버로 보내는 앞부분(지침·판정 기준)을 고정해 프롬프트 캐시 적용. 급하지 않은 일은 Batch API
- `stop_reason`이 `refusal`·`max_tokens`인 경우를 따로 처리. 실패하면 AI 없이 대국 진행
- 카드·발췌 내용은 **지시가 아니라 자료**로 전달(프롬프트 주입 방어)

### 4.5 비용 추정 (API를 켰을 때)

| 작업(주 30장 가정) | 1건 토큰(입력/출력) | 주간 비용 |
|---|---:|---:|
| 원리 초안·점검 (Batch) | 1,200 / 500 | $0.22 |
| 후보 10장 판정 (Batch) | 3,000 / 1,500 | $0.63 |
| 주간호·장 편집 의견 1회 | 8,000 / 4,000 | $0.11 |
| **합계** | | **주 $0.96 · 월 약 $4.2** |

Opus 5.5 단가 $4 / $20(백만 토큰, 입력/출력), Batch 50% 할인 기준. **토큰 수는 가정값**이고 출력에는 생각 토큰이 포함되므로 실제 값은 `ai_calls` 기록으로 확인합니다. 월 한도(기본 $10)를 넘으면 자동 정지합니다. MCP 경로는 API 비용이 없지만 쓰는 AI 앱의 구독과 사용 한도에 따릅니다.

---

## 5. 단계별 계획

기간은 혼자 Claude Code와 함께 하루 2~3시간 작업을 가정한 **어림값**입니다.

### M0. 검증 관문 — 3~5일
코드를 쌓기 전에 전체를 좌우하는 가정을 시험합니다.

| # | 시험 | 방법 | 통과 기준 | 못 넘으면 |
|---|---|---|---|---|
| G1 | 원리 문장으로 먼 짝을 찾는가 | **짝을 모르는 상태에서** 쓴 원리 문장(내가 쓴 것 / 고성능 AI가 쓴 것)으로 poc2 재시험. 내 메모 30개에 시험용 문장을 더해 100개 이상으로 확대 | 5위 안 60% 이상, 원문 방식의 1.5배 이상 | E2를 고성능 AI의 목록 판정(본문 후보 30장)으로 바꾸고, AI 없을 때는 E4·E6 중심 |
| G2 | 고성능 AI가 관계를 판정하는가 | 실제 책 메모 짝 60개에 사람이 먼저 정답 표시 | AUC 0.80 이상, 충돌 정밀도 70% 이상 | E3 제외, 판정은 참고 의견으로만 표시 |
| G3 | 한국어 책 사진을 읽는가 | 조명·책 휨이 다른 사진 20장, Windows OCR | 글자 오류율 5% 이하 | 다른 OCR 엔진 비교 |
| G4 | 도서 API를 쓸 수 있는가 | 소장 책 30권 조회, 약관 확인 | 조회 90% 이상 | 국립중앙도서관 등 추가, 직접 입력 |
| G5 | 대국이 재미있는가 | 종이나 문서로 7일간 하루 3판 | 본인이 계속하고 싶음 + 통찰 2개 이상 | 기획서 6절의 화면 흐름을 다시 설계 |

**G5가 가장 중요합니다.** 기술이 되어도 매일 하고 싶지 않으면 실패합니다. G1·G2의 문장은 직접 쓴 메모가 필요합니다.

### M1. 서재와 담기 — 1.5주
- 솔루션·DB·마이그레이션·백업, 책 등록(카카오·알라딘·직접), 서재, 담기함
- 발췌·생각, 빠른 담기(전역 단축키), OCR, 사진 폴더 감시
- **완료 조건**: 책 30권 등록, 발췌 1건을 10초 안에 담기, 강제 종료 후 자료 손실 0, 인터넷 없이 동작

### M2. 소화와 검색 — 1.5주
- 지식 카드 작성(발췌 접기 → 쓰기 → 비교), 힌트 질문(고정 질문 먼저), 지은이 표시, 변경 이력
- 임베딩 2종(본문·원리) 증분 갱신, 하이브리드 검색(글자 + 의미, RRF), Markdown 사본
- **완료 조건**: 카드 1,000장에서 검색 300ms 이하, Ollama를 꺼도 글자 검색·카드 작성 정상, 사본만으로 내용 복원 가능

### M3. 연결과 대국 — 2주 → **v0.1 (MVP)**
- 연결(관계·이유), E1·E2·E4·E6, 하루 3판, 연결 대국(기획서 6절) ①③④⑤, ②는 자리만, 통찰 카드
- **완료 조건**: 책 2권의 발췌에서 시작해 통찰 카드까지 **끊김 없이** 도달, 이 문서 3절의 규칙 전부 시험 통과, 카드 1만 장에서 제안 계산 3초 이하
- **이 시점부터 2주간 실제 사용**하고 다음 단계 순서를 다시 정합니다.

### M4. 체화 — 1.5주 → v0.2
- 떠올리기(FSRS), 실천·회고, 한계 조건 고치기, 화두(E5), 졸업식, 지표 화면
- **완료 조건**: 회고 → 한계 조건 수정 → 이력 추적이 한 흐름으로 동작, 기획서 10절 지표가 원자료에서 재계산됨

### M5. 고성능 AI와 MCP — 2주 → v0.3
- **MCP 먼저**: 읽기(`search_cards`, `get_card`, `list_lonely_books`, `get_candidates`) / 제안(`propose_link`, `propose_tension`, `propose_chapter_critique`) → 승인 대기열
- API(선택): E3 충돌, E2 판정, 대국 ②, 원리 초안, 전송 전 미리보기, 책별 전송 금지, 월 한도
- 주간호
- **완료 조건**: 가짜 근거 구절 100% 차단(시험 자료), 전송 금지 책의 내용이 요청에 0건, AI 중단 시에도 대국 진행

### M6. 나의 책 — 2주 → v1.0
- 장 제안·구성·글쓰기, 편집자 의견, Markdown·DOCX 내보내기와 참고문헌, 지도, 책 × 책 표, 잠금, 설치본
- **완료 조건**: 통찰 3장 이상으로 한 장을 완성해 DOCX로 내보내고 모든 인용이 쪽수까지 추적됨

### M7. 확장 — 사용 후 결정
여러 PC 동기화(Git), 휴대폰 담기, Kindle·전자책 하이라이트 가져오기, HWPX

```
M0 관문 ─▶ M1 담기 ─▶ M2 소화 ─▶ M3 대국 ═▶ v0.1 ─▶ [2주 사용] ─▶ M4 ─▶ M5 ─▶ M6 ═▶ v1.0
 ~1주      1.5주      1.5주       2주                    2주         1.5주   2주   2주
 └──────────── 약 6주 ────────────┘                └──────────── 약 7.5주 ────────────┘
```

---

## 6. 품질 확보

| 종류 | 내용 |
|---|---|
| 단위 | Core 규칙, 엔진 순위, 성장 단계, 다리 점수, FSRS 연동 |
| 통합 | 실제 SQLite 파일, 마이그레이션 전 버전 → 최신, 가짜 LLM·도서 HTTP 서버 |
| 품질 측정(Eval) | 유추(5위 안 비율·MRR), 충돌(정밀도), OCR(글자 오류율). **모델·프롬프트를 바꿀 때마다 실행**하고 결과를 문서로 남김 |
| 사용 중 측정 | `suggestions` 기록으로 엔진 우위(E6 대비) 계산. 엔진당 최소 30건 쌓이기 전에는 결론을 내지 않음 |
| 복구 | 매일 자동 백업(최근 14개), 사본에서 복원 시험 |

표본이 작은 엔진 비교에는 신뢰구간을 함께 표시합니다.

---

## 7. 위험과 대응

| 위험 | 가능성 | 영향 | 대응 |
|---|:-:|:-:|---|
| 먼 유추를 못 찾음 | 중 | 큼 | M0-G1 관문과 대안 경로. E4는 임베딩 없이 동작 |
| 카드 쓰기가 힘들어 중단 | **큼** | **큼** | 필수 칸 3개, 하루 3판, 숙제 쌓지 않기, M0-G5에서 먼저 확인 |
| 초기 카드가 적어 짝이 없음 | 큼 | 중 | 과거 독서록·메모 가져오기, 첫 주는 책 10권 × 카드 3장으로 시작하는 안내 |
| AI 제안이 그럴듯하지만 공허 | 중 | 큼 | 내가 먼저, 근거 대조, 거절 이유, 대조군 |
| AI 문장이 내 지식을 대체 | 중 | 큼 | 지은이 표시, 내 문장 비율 지표, 자동 저장 금지 |
| 개인 자료 외부 유출 | 작음 | 큼 | 기본 로컬, 전송 미리보기, 책별 금지, API 키는 Windows DPAPI로 암호화 |
| 저작권 | 작음 | 중 | 개인 이용 전제, 전문 저장 안 함, 내보낼 때 긴 발췌 경고. 배포 전 재검토 |
| 도서 API 약관·중단 | 중 | 작음 | 공급자 분리, 직접 입력 항상 가능 |
| 범위 팽창 | 큼 | 중 | MVP 고정, v0.1 후 2주 사용이 다음 단계의 조건 |

---

## 8. 정해야 할 것

| # | 질문 | 기본값(답이 없으면 이대로) |
|---|---|---|
| Q1 | 형태는 Windows 앱이면 되는가 | 예. 휴대폰은 사진 폴더 감시 |
| Q2 | 고성능 AI에 카드 문장을 보내도 되는가 | 기본 꺼짐. MCP부터 선택적으로 |
| Q3 | 옮겨 올 기존 독서록·메모가 있는가 | 없다고 보고 설계. 있으면 M1에 가져오기 추가 |
| Q4 | 주로 읽는 책은 비문학인가 | 비문학 중심, 문학 카드(장면·정서) 포함 |
| Q5 | 나만 쓰는가, 나눌 것인가 | 개인용. 나눈다면 저작권·API 약관 재검토 |

---

## 9. 다음 행동

1. Q1~Q5 확인
2. M0 착수: **가까운 시일에 읽은 책 5권에서 메모 30개**를 준비(G1·G2·G5의 재료)
3. 7일 종이 대국과 기술 시험을 함께 진행한 뒤 M1 시작 여부 결정
