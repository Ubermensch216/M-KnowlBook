# Knowledge Book

읽은 책의 발췌와 생각을 **내 지식과 지혜**로 바꾸는 Windows 독서 앱. 책을 섬처럼 두지 않고, 서로 다른 책의 생각을 이어 새 통찰을 씁니다.

담기 → 소화(지식 카드) → 연결 → 창발(통찰 카드) → 체화(떠올리기·실천·회고)

- **내 PC, 내 파일**: SQLite 원본 + 읽을 수 있는 Markdown 사본. 계정·서버 없음
- **로컬 AI만**: Ollama(`gemma4:e2b`, `bge-m3`)를 이 PC 주소로만 부릅니다. 없어도 모든 핵심 기능이 동작합니다
- **내가 먼저, AI는 나중**: 대국에서 내 답을 쓴 뒤에만 AI 의견이 열리고, AI 문장은 늘 `AI 제안`으로 표시됩니다

## 실행

```powershell
dotnet run --project src\KnowlBook.App
```

```powershell
dotnet test
```

처음에는 **설정 > 예제 서재 넣기**를 누르면 바로 대국을 해 볼 수 있습니다. 자료 폴더는 `문서\KnowledgeBook`이며 `KNOWLBOOK_HOME`으로 바꿀 수 있습니다.

## 문서

- [벤치마킹](docs/01_BENCHMARK.md) · [기획서](docs/02_PRODUCT_PLAN.md) · [구현 계획](docs/03_IMPLEMENTATION_PLAN.md) · [진행 보고](docs/04_PROGRESS.md)
- [M0 기술 관문 결과](spikes/m0/RESULTS.md)
