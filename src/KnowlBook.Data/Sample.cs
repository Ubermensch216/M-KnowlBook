using KnowlBook.Core;

namespace KnowlBook.Data;

/// <summary>
/// 예제 서재 (M7 첫 사용): three made-up non-fiction books, a few pieces and cards, so a new user reaches the first game at once.
/// All text is invented for the example; no real book is quoted. Only put into an empty library.
/// </summary>
public static class SampleLibrary
{
    public static bool Seed(Store s)
    {
        if (s.Books().Count > 0 || s.Cards(true).Count > 0) return false;
        s.Db.Tx(() =>
        {
            string forest = s.AddBook("(예제) 불과 숲의 생태학", "예제 저자 가", BookStatus.Done);
            string bank = s.AddBook("(예제) 위기의 금융사", "예제 저자 나", BookStatus.Reading);
            string habit = s.AddBook("(예제) 작은 습관의 과학", "예제 저자 다", BookStatus.Reading);
            s.AddBook("(예제) 느린 생각의 기술", "예제 저자 라", BookStatus.Want);
            s.AddBook("(예제) 도시는 왜 붐비는가", "예제 저자 마", BookStatus.Want);

            var f = s.SavePieces(forest, EntryParser.Parse([
                "> 작은 산불을 모두 막은 숲에는 마른 덤불이 쌓여, 결국 한 번의 큰불에 모두 탄다. p.41",
                "! 우리 팀도 사소한 문제를 덮다가 크게 터졌다",
                "> 불에 탄 자리에서 먼저 자라는 풀이 흙을 붙잡아 숲이 다시 돌아온다. p.88",
            ]));
            var b = s.SavePieces(bank, EntryParser.Parse([
                "> 망해야 할 은행을 번번이 살려 주자, 은행들은 더 위험한 대출을 늘렸다. p.210",
                "? 그렇다면 작은 파산을 일부러 허용해야 하나?",
                "> 규제가 강한 시기에는 혁신 상품이 줄었지만 큰 사고도 드물었다. p.233",
            ]));
            var h = s.SavePieces(habit, EntryParser.Parse([
                "> 매일 2분이라도 하는 사람은 한 달에 한 번 몰아서 하는 사람보다 오래 간다. p.17",
                "~ 운동도, 글쓰기도 그렇다",
            ]));

            string c1 = s.CreateCard(new("claim", "작은 불을 막을수록 큰불이 준비된다",
                "작은 불이 덤불을 태워 줘야 할 때 막아 버리면 탈 것이 쌓여 한 번에 무너진다.",
                "작은 손실을 계속 막으면 위험이 쌓여 큰 붕괴로 온다", "회복력이 없는 생태계에는 맞지 않는다", "팀에서 사소한 이슈를 덮었을 때"), [new(f[0], null), new(null, f[1])]);
            string c2 = s.CreateCard(new("claim", "구제금융은 다음 위기를 키운다",
                "실패해도 살려 준다는 믿음이 생기면 더 위험한 선택을 한다.",
                "", "", ""), [new(b[0], null)]);
            string c3 = s.CreateCard(new("claim", "꾸준한 작은 반복이 몰아치기를 이긴다",
                "양보다 빈도가 오래 가게 만든다.",
                "작은 투입을 자주 하면 큰 투입을 가끔 하는 것보다 오래 유지된다", "", "글쓰기 습관"), [new(h[0], null)]);
            string c4 = s.CreateCard(new("claim", "강한 규제는 사고와 혁신을 함께 줄인다",
                "위험을 막는 틀은 새로운 시도도 막는다.",
                "변동을 억누르면 나쁜 변동과 좋은 변동이 함께 사라진다", "안전이 중요한 분야에서는 규제가 오히려 신뢰를 만들어 혁신을 돕는다", ""), [new(b[2], null)]);
            string c5 = s.CreateCard(new("claim", "불탄 자리에서 회복이 시작된다",
                "파괴 뒤에 먼저 오는 것들이 다음 질서를 만든다.",
                "", "", ""), [new(f[2], null)]);
            s.AddLink(c1, c4, Relation.Tension, "작은 변동을 막는 것이 좋은가에 대해 서로 다른 답을 한다", "안전이 중요한 분야");
            s.AddQuestion("작은 실패는 언제 약이 되고 언제 독이 되는가?");
            _ = (c2, c3, c5);
        });
        return true;
    }
}
