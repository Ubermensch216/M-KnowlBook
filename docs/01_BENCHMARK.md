# Knowledge Book 벤치마킹 보고서

작성일: 2026-11-30 · 관련 문서: [기획서](02_PRODUCT_PLAN.md) · [구현 계획](03_IMPLEMENTATION_PLAN.md)

**근거 등급** — **[공식]** 제작사 페이지나 문서를 직접 읽음 · **[3자]** 리뷰·경쟁사 비교글을 읽음 · **[요약]** 검색 결과 요약만 확인(원문 미확인) · **[실측]** 이 PC에서 직접 시험
웹 원문은 조회 도구의 요약을 거쳐 읽었습니다. 제품을 설치해 써 보지는 않았습니다.

---

## 1. 결론

1. **"책과 책을 AI가 연결"하는 제품은 이미 있습니다.** Readwise(Themed Connections), Napkin, DotReader, Avid, BookLoop가 이를 내세웁니다. 연결 기능 자체는 차별점이 아닙니다.
2. **비어 있는 자리는 연결 다음입니다.** 조사한 제품은 대체로 "AI가 연결을 찾아 **보여주는**" 데서 끝납니다. 사용자가 그 연결을 **자기 문장으로 만들고, 시험하고, 삶에 적용해 고쳐 쓰는** 과정까지 하나로 이은 제품은 찾지 못했습니다.
3. **국내 독서 앱은 기록·습관·소셜에 집중합니다.** 확인한 범위에서 지식 연결 기능은 없었습니다. 밀리의서재 AI는 한 권 안의 질의응답과 책 추천입니다.
4. **연구는 "AI가 대신 해 주는" 설계를 경고합니다.** 스스로 만들어 낸 것이 더 잘 기억되고, 가드레일 없는 AI는 나중 실력을 떨어뜨렸습니다(5절).
5. **단순 임베딩 유사도로는 "다른 분야, 같은 원리"를 찾지 못합니다.** 이 PC에서 확인했습니다(6절). 이것이 창발 엔진의 핵심 기술 과제입니다.

> **전략 한 줄**: 남들이 하는 "AI가 찾아 주는 연결" 위에, 아무도 잘 하지 않는 **"내가 완성하는 지식"** 을 얹는다.

---

## 2. 조사 대상과 비교

다섯 단계(기획서의 핵심 흐름)로 비교했습니다. ● 핵심 기능 · ◐ 일부 · ○ 없음 또는 확인 안 됨

| 제품 | 담기 | 소화 | 연결 | 창발 | 체화 | 근거 |
|---|:-:|:-:|:-:|:-:|:-:|---|
| **Readwise / Reader** | ● | ◐ | ◐ | ○ | ● | [공식] |
| **Napkin** | ● | ○ | ● | ◐ | ○ | [공식] |
| **DotReader** | ● | ○ | ● | ◐ | ○ | [공식·홍보글] |
| **Avid** | ● | ◐ | ◐ | ○ | ○ | [요약] |
| **BookLoop** | ○ | ◐ | ◐ | ○ | ○ | [요약] |
| **Recall** | ● | ○ | ● | ○ | ● | [3자: 자사 비교글] |
| **Heptabase** | ● | ● | ● | ◐ | ○ | [공식] |
| **Obsidian + Smart Connections** | ◐ | ● | ● | ○ | ○ | [요약] |
| **NotebookLM** | ● | ○ | ◐ | ◐ | ○ | [3자] |
| **Kindle Ask This Book** | ○ | ○ | ○ | ○ | ○ | [요약] |
| **밀리의서재 AI 독파밍** | ○ | ◐ | ○ | ○ | ○ | [요약: 언론] |
| **북적북적·북모리·리더스·플라이북·모담** | ● | ○ | ○ | ○ | ○ | [요약: 스토어·블로그] |
| **Bookshelf·StoryGraph·Fable·Margins** | ● | ○ | ○ | ○ | ○ | [3자: TechCrunch] |
| **Knowledge Book (목표)** | ● | ● | ● | ● | ● | — |

조사하지 못한 제품: Tana, Glasp, LiquidText, BookFusion, Shortform, Snipd, Screvi, Fabric. 이름만 확인했거나 자료를 찾지 못했습니다.

---

## 3. 주요 제품에서 배울 것

### 3.1 Readwise — 가장 완성된 기준점
- **Daily Review**: 하이라이트를 확률적으로 다시 보여 줍니다. 자료마다 빈도를 조절할 수 있고, 한 번 나온 것은 확률이 크게 낮아집니다. [공식][rw-review]
- **Mastery**: 기억 확률이 반감기(7·14·28일)로 줄고, 50% 이하가 되면 복습 후보가 됩니다. [공식][rw-review]
- **Themed Connections**: 하이라이트가 100개를 넘으면 **매주 토요일, AI가 찾은 주제로 여러 자료의 하이라이트 5개**를 묶어 보냅니다. [공식][rw-review]
- **Global Ghostreader·MCP**: 서재 전체와 대화하며 근거 구절을 인용합니다. 외부 AI가 의미·전문 검색을 쓸 수 있습니다. [공식][rw-aug] 2026-10-30에 MCP 책 도구 13개가 추가됐습니다. [공식][rw-log]
- 가격: Full 월 $9.99(연간 결제). [공식][rw-price]
- **가져올 것**: 매주 정해진 때 도착하는 연결, 근거 인용, MCP 개방, 확률 기반 복습.
- **한계**: 연결의 단위가 **원문 하이라이트 묶음**입니다. 사용자가 무엇을 깨달았는지가 남지 않습니다.

### 3.2 Napkin — 생각의 연상
- 책 구절과 질문을 모으면 AI가 뜻밖의 연상을 찾아 "짧은 생각의 흐름"을 만듭니다. 폴더·태그가 없습니다. [공식][napkin]
- 초기 데스크톱 시제품은 2026-06-30 종료, 현재는 iPhone 전용이며 영어에 맞춰져 있습니다. [공식][napkin]
- **가져올 것**: 정리 부담 없는 담기, 한 번에 조금씩 보여 주는 흐름.
- **교훈**: 서비스가 끝나면 지식도 갇힙니다 → **로컬 저장과 열린 형식이 필수**.

### 3.3 DotReader · Avid · BookLoop — 가장 가까운 신생 경쟁자
- **DotReader**: 사진·음성·Kindle로 하이라이트를 담고 지식 그래프를 자동으로 만듭니다. 생각 사이의 관계, **저자 간 모순**, 주제를 자동으로 찾는다고 합니다. 홍보글 기준이며 검증된 후기는 없습니다. [공식·홍보글][dot] [요약][dot-s]
- **Avid**: Kindle·Apple Books·Readwise·Kobo 하이라이트를 가져와 책 사이의 생각을 잇습니다. [요약]
- **BookLoop**: 읽은 책의 개념을 AI가 **대화로 되묻고 도전**합니다. 개념 140여 개 목록을 둡니다. [요약]
- **가져올 것**: 모순 탐지(동의만 모으지 않기), 도전하는 대화.
- **한계**: 정리 노력을 없애는 것을 장점으로 내세웁니다. 우리 목적(지식으로 승화)에는 그 노력이 바로 핵심입니다.

### 3.4 Recall — 자동 지식 그래프 + 퀴즈
- 저장하면 요약·분류·지식 그래프가 자동 생성되고, 퀴즈와 간격 반복이 있습니다. 책·Kindle 지원은 언급이 없습니다. [3자][recall]
- **가져올 것**: 연결과 복습의 결합.

### 3.5 Heptabase — 펼쳐 놓고 생각하기
- 여러 자료를 카드로 나눠 화이트보드에 나란히 놓습니다. MCP 서버를 제공합니다(도구 65개). [공식][hepta]
- **가져올 것**: 두 카드를 **나란히 놓고 비교**하는 화면. 5.2절의 연구와 일치합니다.

### 3.6 Zettelkasten · Evergreen notes — 방법론의 원류
- Luhmann은 메모 상자를 **서로 놀라게 할 수 있는 소통 상대**로 보았고, 연결되지 않은 메모는 잃어버리기 쉽다고 했습니다. [3자: 번역문][zettel]
- Matuschak: 메모는 **원자적**, **개념 중심**(책 중심이 아님), **촘촘히 연결**, 위계보다 연상, 나를 위해 쓰기. [공식][evergreen]
- **가져올 것**: 지식 카드의 단위는 책이 아니라 **개념·주장**. 책 사일로를 없애는 구조적 해법입니다.

### 3.7 국내 서비스
- **밀리의서재**: AI 독파밍(읽는 책에 질문하고 원문 쪽으로 이동), AI 브리핑(2026-10-20 발표, 검색 요약·연관 도서). [요약][millie]
- **북적북적·북모리·리더스·플라이북·모담**: 책 탑, 타이머, 소셜, 키워드 리뷰 등 기록·습관 중심. [요약]
- **가져올 것**: 바코드(ISBN) 등록, 가벼운 시작, 책이 쌓이는 시각적 보람.

### 3.8 시장 신호
- **Mem**은 2026-12-18 읽기 전용, 2027-01-15 종료 예정입니다. [3자: 경쟁사 글][recall] 저장소를 남에게 맡기는 위험을 보여 줍니다.
- **Kindle Ask This Book**은 작가·출판사의 선택권이 없다는 이유로 Authors Guild의 반발을 샀습니다. [요약] 책 전문을 AI에 넣는 방식은 피합니다.

---

## 4. 빈자리 — 차별화 기회

| # | 시장의 빈자리 | Knowledge Book의 답 |
|---|---|---|
| G1 | 연결의 단위가 원문 하이라이트 | 내 문장으로 쓴 **지식 카드**를 연결 |
| G2 | AI가 연결의 이유까지 써 줌 | **내가 먼저** 공통점을 쓰고 AI는 **나중에** 답을 공개 |
| G3 | 비슷한 주제끼리만 묶임 | **주제는 멀고 원리는 같은** 짝을 따로 찾음 |
| G4 | 제안이 쓸모 있었는지 모름 | **무작위 짝을 몰래 섞어** 엔진이 우연보다 나은지 측정 |
| G5 | 기억 복습에서 끝 | **실천과 회고**가 지식 카드의 한계 조건을 고쳐 씀 |
| G6 | 기록이 흩어진 채 남음 | 통찰이 모여 **'나의 책' 한 권**으로 편찬 |
| G7 | 영어·클라우드 중심 | 한국어·한국 책, **내 PC 저장**, 열린 형식 |

---

## 5. 연구 근거와 설계 함의

| # | 발견 | 출처 | 설계 함의 |
|---|---|---|---|
| 5.1 | 스스로 생성한 정보가 읽기만 한 정보보다 잘 기억됨. 메타분석 86개 연구, 효과 크기 0.40 | Bertsch 외 2007 [요약][gen] | 지식 카드는 **반드시 내 문장** |
| 5.2 | 사례 비교 학습이 다른 방식보다 효과적. **공통점만 찾게 하고, 원리는 비교 뒤에 제시**할 때 가장 좋음. 효과 크기는 출판본 d=.50, 예비판 d=.60 | Alfieri 외 2013 [요약][alf] · 예비판 원문 확인 [공식][alf-pre] | **연결 대국**: 나란히 보기 → 내가 공통점 쓰기 → AI 원리 공개 |
| 5.3 | 인출 연습·분산 학습이 가장 효과적. "왜?" 묻기와 자기 설명은 유망. **밑줄과 요약은 효과 낮음** | Dunlosky 2013 [공식][dun] | 발췌는 출발점일 뿐. 복습은 다시 읽기가 아니라 **떠올리기** |
| 5.4 | 고등학생 약 1,000명: 일반 GPT 사용 시 연습 +48%, **AI를 치우자 −17%**. 힌트형은 연습 +127%, 하락은 대부분 사라짐 | Bastani 외, PNAS 2025 [공식][bas] | AI는 답이 아니라 **질문·힌트**를 먼저 |
| 5.5 | 먼 분야에서 영감을 얻게 하면 **사람의** 독창성이 오름(b=0.36). LLM 평균은 뚜렷한 이득 없음. 사람은 겉모습을, **LLM은 작동 원리를** 옮기는 경향 | Liu 외 2026 [공식][liu] | AI는 **먼 짝과 원리**를 제시하고 도약은 사람이. 단, 구조/겉모습 분류는 저자 1인 채점 |
| 5.6 | 생성형 AI는 개인의 창의성 평가를 높이지만 결과물끼리 **서로 비슷해짐** | Doshi & Hauser 2024 [요약][doshi] | AI 문장을 그대로 저장하지 않음. 출처(나/AI)를 항상 표시 |
| 5.7 | Swanson ABC: A–B, B–C는 알려졌으나 A–C는 미발견인 관계 찾기. 단점은 후보 폭발, 관계 추출 품질 의존 | Kastrin 외 2025 [공식][lbd] | **내가 승인한 연결만** 재료로 써서 후보 폭발과 품질 문제를 함께 줄임 |

5.1·5.6은 원문 접근이 막혀 검색 요약만 확인했습니다. 5.4는 수학 학습 실험이므로 독서에 그대로 적용된다고 단정할 수 없습니다.

---

## 6. 기술 실측 — 창발 엔진이 가능한가 [실측]

**질문**: 분야는 다르지만 같은 원리를 담은 메모 짝을 자동으로 찾을 수 있는가?

- 환경: i5-13500, RAM 16GB, GPU 없음. Ollama `bge-m3`(임베딩), `gemma4:e2b`(생성)
- 자료: 직접 지은 가상 메모. 같은 원리의 짝 12쌍(24개) + 소재만 같은 방해 메모 24개. 각 메모의 짝이 나머지 47개 중 몇 위에 오는지 측정
- 스크립트: [poc1](poc/poc1_raw_vs_local_principle.py) · [poc2](poc/poc2_reworded_tag_judge.py)

| 방법 | 1위 | 5위 안 | MRR | 해석 |
|---|---:|---:|---:|---|
| A. 원문 임베딩 (짝의 문형이 닮음) | 5/24 | 20/24 | 0.473 | 좋아 보이지만 문형이 닮은 덕 |
| **A2. 원문 임베딩 (실제 메모처럼 다시 씀)** | **1/24** | **8/24** | **0.214** | **현실 조건에서는 약함** |
| B. 로컬 소형 모델이 뽑은 원리 문장 (A 자료) | 4/24 | 7/24 | 0.262 | 같은 자료의 원문(A)보다 **나빠짐** |
| C. 원문+로컬 원리 합산 (A 자료) | 9/24 | 16/24 | 0.496 | 원문과 큰 차이 없음 |
| D. 사람이 쓴 원리 문장 (상한 참고용) | 24/24 | 24/24 | 1.000 | **편향 있음**: 짝을 아는 상태에서 씀 |

| 로컬 소형 모델(`gemma4:e2b`)의 판정 | 결과 |
|---|---|
| 작동 원리 13종 중 고르기 (A2 자료) | 원리 메모 17/24 정답, 방해 메모를 "해당 없음"으로 거른 것은 **3/24** |
| 두 메모가 같은 원리인지 판정 | AUC **0.503** (무작위와 같음) |
| 속도 | 원리 추출 평균 1.5초, 분류 1.3초, 쌍 판정 0.6초 |
| 임베딩 속도 | 48개 1.9초 |

**함의**
1. 원문 임베딩은 **"비슷한 주제" 찾기와 검색**에만 씁니다.
2. 로컬 소형 모델에 **원리 추출과 관계 판정을 맡기지 않습니다**.
3. 원리 문장이 잘 쓰이면 임베딩으로 짝을 찾을 **여지**가 있습니다(D). 다만 D는 성능 근거가 아닙니다. 짝을 모르는 상태에서 쓴 원리 문장으로 다시 시험해야 하며, 이것이 **구현 계획 M0의 통과 조건**입니다.
4. 교육 근거(5.1)와 기술 근거가 **같은 곳**을 가리킵니다. **내가 쓴 "원리 한 문장"** 은 학습에 도움이 되고, 동시에 창발 엔진의 색인이 될 수 있습니다.

표본이 작고(12쌍) 모두 지어낸 문장이라 방향을 보는 용도입니다.

---

## 7. 외부 서비스 조건

| 항목 | 확인 내용 | 남은 확인 |
|---|---|---|
| 카카오 책 검색 | 하루 30,000건. 제목·ISBN·저자·출판사 검색, 책 소개·표지 주소 제공 [공식][kakao-q] [공식][kakao-d] | 결과 저장·캐시 허용 범위(공식 답변 확인 실패) |
| 알라딘 TTB | 하루 5,000건. 상품 조회에서 **목차**·분야 제공 [공식][aladin] | 문서 표기가 2007년이라 현행 약관 확인 필요 |
| 저작권 | 제30조 사적 복제는 비영리·개인 범위에서 허용. 업무상 이용은 제외된다는 판례가 있고, 공유·배포는 별도 검토 [요약] | 법률 자문이 아님. 배포판을 낼 때 재확인 |
| FSRS(.NET) | `FSRS.Core`, `FsrsSharp`, `Fsrs.Sharp` 존재 [요약] | 버전·라이선스 확인 |

---

## 8. 출처

[rw-review]: https://docs.readwise.io/readwise/docs/faqs/reviewing-highlights
[rw-aug]: https://readwise.io/reader/update-aug2026
[rw-log]: https://docs.readwise.io/changelog
[rw-price]: https://readwise.io/pricing
[napkin]: https://www.napkin.one/
[dot]: https://www.producthunt.com/p/dotreader-your-reading-connected
[dot-s]: https://www.producthunt.com/products/dotreader-info/reviews
[recall]: https://www.recall.it/compare/best-second-brain-apps
[hepta]: https://heptabase.com/
[zettel]: https://zettelkasten.de/communications-with-zettelkastens/
[evergreen]: https://notes.andymatuschak.org/Evergreen_notes
[millie]: https://www.ddaily.co.kr/page/view/2026102014534352853
[gen]: https://pubmed.ncbi.nlm.nih.gov/17645161/
[alf]: https://www.academia.edu/3708913/Learning_through_Case_Comparisons_A_Meta_Analytic_Review
[alf-pre]: https://files.eric.ed.gov/fulltext/ED528947.pdf
[dun]: https://www.aft.org/ae/fall2013/dunlosky
[bas]: https://ideas.repec.org/a/nas/journl/v122y2025pe2422633122.html
[liu]: https://arxiv.org/html/2603.19087
[doshi]: https://pmc.ncbi.nlm.nih.gov/articles/PMC11244532
[lbd]: https://arxiv.org/html/2506.12385
[kakao-q]: https://developers.kakao.com/docs/ko/getting-started/quota
[kakao-d]: https://developers.kakao.com/docs/ko/daum-search/dev-guide
[aladin]: https://www.aladin.co.kr/ttb/apiguide.aspx

- Readwise: [복습 문서][rw-review], [2026년 8월 업데이트][rw-aug], [변경 기록][rw-log], [가격][rw-price]
- [Napkin][napkin] · [DotReader][dot] · [후기 쪽][dot-s] · [Recall의 비교글][recall] · [Heptabase][hepta]
- [Avid(App Store)](https://apps.apple.com/app/id6757624905) · [BookLoop(App Store)](https://apps.apple.com/us/app/bookloop/id6758735534) · [Smart Connections](https://community.obsidian.md/plugins/smart-connections)
- [Communications with Zettelkastens][zettel] · [Evergreen notes][evergreen]
- [밀리의서재 AI 브리핑][millie] · [AI 독파밍](https://www.kmjournal.net/news/articleView.html?idxno=8882) · [북적북적](https://apps.apple.com/KR/app/id1472538417) · [모담](https://apps.apple.com/kr/app/modam/id6757088246) · [TechCrunch 독서 앱 5종](https://techcrunch.com/2026/10/25/5-best-apps-track-reading-discover-new-books/) · [Authors Guild 성명](https://authorsguild.org/news/statement-on-amazon-kindle-ask-this-book-ai-feature/)
- 연구: [Bertsch 2007][gen] · [Alfieri 2013][alf] · [예비판][alf-pre] · [Dunlosky 2013][dun] · [Bastani 2025][bas] · [Liu 2026][liu] · [Doshi & Hauser 2024][doshi] · [Kastrin 2025][lbd]
- API: [카카오 쿼터][kakao-q] · [카카오 책 검색][kakao-d] · [알라딘][aladin] · [저작권 사적복제 해설](https://www.nepla.ai/wiki/지식재산/저작권/사적복제-1zp8jl2k0nj4) · [FSRS.Core](https://www.nuget.org/packages/FSRS.Core)
