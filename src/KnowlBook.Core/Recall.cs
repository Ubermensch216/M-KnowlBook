namespace KnowlBook.Core;

public enum Grade { Again = 1, Hard = 2, Good = 3, Easy = 4 }

public sealed record RecallState(double Stability, double Difficulty, int Reps, int Lapses, DateTime? LastReview, DateTime Due);

/// <summary>
/// FSRS-4.5 with its published default weights and 90% target retention. The interval for 90% retention equals the stability in days,
/// which keeps the formula short. Only the scheduler; the question shown never repeats the card's text (기획서 3절 ⑤).
/// </summary>
public static class Fsrs
{
    public static readonly double[] W =
        [0.4872, 1.4003, 3.7145, 13.8206, 5.1618, 1.2298, 0.8975, 0.031, 1.6474, 0.1367, 1.0461, 2.1072, 0.0793, 0.3246, 1.587, 0.2272, 2.8755];

    public static RecallState New(DateTime now) => new(0, 0, 0, 0, null, now);

    public static double Retrievability(double elapsedDays, double stability) =>
        stability <= 0 ? 0 : Math.Pow(1 + elapsedDays / (9 * stability), -1);

    public static RecallState Review(RecallState s, Grade g, DateTime now)
    {
        double stability, difficulty;
        int lapses = s.Lapses;
        if (s.Reps == 0 || s.LastReview is null)
        {
            stability = W[(int)g - 1];
            difficulty = Math.Clamp(W[4] - W[5] * ((int)g - 3), 1, 10);
        }
        else
        {
            double elapsed = Math.Max(0, (now - s.LastReview.Value).TotalDays);
            double r = Retrievability(elapsed, s.Stability);
            double d0Good = W[4];
            difficulty = Math.Clamp(W[7] * d0Good + (1 - W[7]) * (s.Difficulty - W[6] * ((int)g - 3)), 1, 10);
            if (g == Grade.Again)
            {
                lapses++;
                stability = Math.Min(s.Stability, W[11] * Math.Pow(difficulty, -W[12]) * (Math.Pow(s.Stability + 1, W[13]) - 1) * Math.Exp(W[14] * (1 - r)));
            }
            else
            {
                double hard = g == Grade.Hard ? W[15] : 1, easy = g == Grade.Easy ? W[16] : 1;
                stability = s.Stability * (1 + Math.Exp(W[8]) * (11 - difficulty) * Math.Pow(s.Stability, -W[9]) * (Math.Exp(W[10] * (1 - r)) - 1) * hard * easy);
            }
        }
        stability = Math.Max(0.1, stability);
        double days = g == Grade.Again ? Math.Min(1, stability) : Math.Max(1, Math.Round(stability));
        return new RecallState(stability, difficulty, s.Reps + 1, lapses, now, now.AddDays(Math.Min(days, 365)));
    }

    /// <summary>Questions that make me recall instead of re-read.</summary>
    public static string PromptFor(Card c) =>
        c.Principle.Length > 0 ? $"이 원리가 담긴 내 카드의 주장은? — \"{c.Principle}\"" : $"\"{Text.Short(c.Claim, 40)}\" — 왜 그런가요? 내 말로 설명해 보세요.";

    public static string LinkPrompt(Card c, Card other, string relation) =>
        $"\"{Text.Short(c.Claim, 40)}\" 와 {Relation.Label(relation)} 관계였던 다른 책의 주장은?";
}
