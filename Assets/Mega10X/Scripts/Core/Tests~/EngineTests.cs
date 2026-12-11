// Logic tests for Mega10xEngine, runnable without Unity (Unity ignores this "Tests~" folder):
//   csc /out:EngineTests.exe ..\Mega10xEngine.cs EngineTests.cs && EngineTests.exe [spins]
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mega10X.Core;

public static class EngineTests
{
    private static int _failures;

    private static void Check(bool ok, string what)
    {
        Console.WriteLine((ok ? "  PASS  " : "  FAIL  ") + what);
        if (!ok) _failures++;
    }

    public static int Main(string[] args)
    {
        int spins = args.Length > 0 ? int.Parse(args[0]) : 2000000;
        var ci = CultureInfo.InvariantCulture;
        var engine = new Mega10xEngine(new MemoryConfigStore(), new Random(12345));
        RtpConfig config = engine.GetRtpConfig();

        Console.WriteLine("Configured RTP: " + engine.ComputeRtpPercent(config).ToString("F4", ci) + "%");
        Check(Math.Abs(engine.ComputeRtpPercent(config) - 90) < 0.05, "default config fits the 90% target");
        Check(config.Tiers.All(t => t.PayoutMultiplier == null || t.PayoutMultiplier == Math.Round(t.PayoutMultiplier.Value)), "every pay is a whole x of the bet");
        Check(Math.Abs(config.Tiers.Sum(t => t.FrequencyPercent) - 100) < 1e-6, "tier frequencies sum to 100%");

        // --- Simulation -------------------------------------------------------------------------
        double bet = 1, wagered = 0, paid = 0, balance = 0;
        var tierCounts = new Dictionary<string, int>();
        var multCounts = new Dictionary<int, int>();
        int mismatches = 0, badLosses = 0, badBalance = 0, badReels = 0, badWinning = 0;
        for (int i = 0; i < spins; i++)
        {
            SpinResult r = engine.Spin(bet, balance);
            wagered += bet;
            paid += r.WinAmount;
            if (Math.Abs(r.Balance - Math.Round((balance - bet + r.WinAmount) * 100) / 100) > 1e-9) badBalance++;
            balance = r.Balance;
            string key = r.WinTierKey.HasValue ? r.WinTierKey.Value.ToString() : "loss";
            int c; tierCounts.TryGetValue(key, out c); tierCounts[key] = c + 1;
            if (r.WinAmount > 0) { multCounts.TryGetValue(r.WildMultiplier, out c); multCounts[r.WildMultiplier] = c + 1; }

            for (int k = 0; k < 3; k++)
                if (r.Reels[k].Length != 3 || r.Reels[k][1] != r.LineSymbols[k]) badReels++;

            if (r.WinTierKey.HasValue)
            {
                // The landed line must score exactly what was paid, with the same multiplier.
                int wm; bool[] win;
                double pay = Mega10xEngine.ScoreLine(r.LineSymbols, config, out wm, out win);
                if (Math.Abs(pay - r.Multiplier) > 1e-9 || wm != r.WildMultiplier) mismatches++;
                if (!win.SequenceEqual(r.WinningReels)) badWinning++;
                if (r.HalfStopReels.Any(h => h)) badLosses++;
            }
            else
            {
                // A loss: at least one reel half-stops, no pay, and the full-stop symbols can't make a win.
                if (!r.HalfStopReels.Any(h => h) || r.WinAmount != 0) badLosses++;
                for (int k = 0; k < 3; k++)
                    if (!r.HalfStopReels[k] && (r.LineSymbols[k] == Sym.CHERRY || r.LineSymbols[k] == Sym.TEN_X || r.LineSymbols[k] == Sym.THREE_X)) badLosses++;
            }
        }
        double rtp = paid / wagered * 100;
        Console.WriteLine();
        Console.WriteLine("Simulated " + spins + " spins: RTP " + rtp.ToString("F3", ci) + "%");
        foreach (var kv in tierCounts.OrderByDescending(kv => kv.Value))
            Console.WriteLine("  " + kv.Key.PadRight(24) + (100.0 * kv.Value / spins).ToString("F4", ci) + "%");
        Console.WriteLine("  wild multipliers on wins: " + string.Join(", ", multCounts.OrderBy(kv => kv.Key).Select(kv => "x" + kv.Key + "=" + kv.Value)));
        Console.WriteLine();
        Check(Math.Abs(rtp - 90) < 3.0, "simulated RTP within 3 points of 90% (jackpot tiers make it noisy)");
        Check(mismatches == 0, "every winning line scores exactly what was paid (" + mismatches + " mismatches)");
        Check(badWinning == 0, "winning-reel flags match the line (" + badWinning + " bad)");
        Check(badLosses == 0, "losses always half-stop and never show a paying symbol (" + badLosses + " bad)");
        Check(badReels == 0, "each reel's middle symbol is the payline symbol (" + badReels + " bad)");
        Check(badBalance == 0, "balance = before - bet + win every spin (" + badBalance + " bad)");

        // --- Config persistence -------------------------------------------------------------------
        var store = new MemoryConfigStore();
        var e2 = new Mega10xEngine(store, new Random(1));
        var custom = new RtpConfig(85, e2.GetDefaultConfig().Tiers);
        e2.SetRtpConfig(custom);
        Check(Math.Abs(e2.ComputeRtpPercent(e2.GetRtpConfig()) - 85) < 0.05, "saved 85% config is re-fitted to 85%");
        e2.SetRtpConfig(new RtpConfig(99, e2.GetDefaultConfig().Tiers));
        Check(Math.Abs(e2.ComputeRtpPercent(e2.GetRtpConfig()) - 90) < 0.05, "a 99% target is capped at 90%");
        store.Save(Mega10xEngine.RtpConfigStorageKey, "{not json");
        Check(Math.Abs(e2.ComputeRtpPercent(e2.GetRtpConfig()) - 90) < 0.05, "corrupt saved config falls back to the default");
        // A config saved before anyWild existed gets it back at its default.
        var old = e2.GetDefaultConfig().Tiers.Where(t => t.Key != TierKey.anyWild).ToList();
        e2.SetRtpConfig(new RtpConfig(90, old));
        Check(e2.GetRtpConfig().Tiers.Any(t => t.Key == TierKey.anyWild), "missing anyWild tier is restored");
        string json = Mega10xEngine.SerializeConfig(engine.GetDefaultConfig());
        RtpConfig parsed = Mega10xEngine.ParseConfig(json);
        Check(parsed != null && parsed.Tiers.Count == 15 && parsed.Tiers[0].PayoutMultiplier == null, "config JSON round-trips");

        // --- Player Reward free spins -----------------------------------------------------------
        var e3 = new Mega10xEngine(new MemoryConfigStore(), new Random(7));
        e3.PendingReward = new PlayerReward("r1", 1234);
        e3.Spin(1, 100);
        RewardSpinState state = e3.RewardFreeSpinsState();
        Check(state != null && state.Left == 5 && state.Total == 5, "a claimed reward queues 5 free spins");
        double rewardPaid = 0, bal = 100;
        for (int i = 0; i < 5; i++)
        {
            SpinResult r = e3.Spin(1, bal);
            Check(Math.Abs(r.Balance - (bal + r.WinAmount)) < 1e-9 && r.RewardId == "r1", "free spin " + (i + 1) + " takes no bet and carries the reward id");
            bal = r.Balance;
            rewardPaid += r.WinAmount;
        }
        Check(e3.RewardFreeSpinsState() == null, "free spins end after the last one");
        Check(rewardPaid <= 12.34 + 1e-9, "free spins never pay more than the reward (" + rewardPaid.ToString("F2", ci) + " of 12.34)");

        Console.WriteLine();
        Console.WriteLine(_failures == 0 ? "ALL TESTS PASSED" : _failures + " TEST(S) FAILED");
        return _failures == 0 ? 0 : 1;
    }
}
