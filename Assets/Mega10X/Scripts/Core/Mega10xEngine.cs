// Mega 10X Pay game logic: RNG, paytable, RTP control, wild multipliers and Player Reward free
// spins. A line-for-line port of the PixiJS build's api.ts (+ the shared rtpRules / houseHold /
// playerReward helpers it used). Every spin is decided here, outcome-first: the tier is rolled by
// frequency, then the wild multiplier, then a payline is picked from every line that pays exactly
// that, so what lands on the reels always matches what is paid.
//
// No UnityEngine dependency and C# 5-compatible on purpose: the same file is compiled outside
// Unity by the logic tests (Tests~/EngineTests.cs).

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;

namespace Mega10X.Core
{
    public enum Sym { TEN_X, THREE_X, SEVEN, SEVEN_BAR, TRIPLE_BAR, DOUBLE_BAR, SINGLE_BAR, CHERRY }

    public enum TierKey
    {
        loss, oneCherry, twoCherry, cherry, singleBar, doubleBar, tripleBar, sevenBar, seven,
        any3BarFamilyMix, any3SingleBarSevenBar, any3SevenSevenBar, threeX, tenX,
        /// <summary>a 10X / 3X on the payline with no other win: pays this × its multiplier</summary>
        anyWild
    }

    public class TierRow
    {
        public TierKey Key;
        public double FrequencyPercent;
        /// <summary>null = the loss tier (pays nothing)</summary>
        public double? PayoutMultiplier;

        public TierRow(TierKey key, double frequencyPercent, double? payoutMultiplier)
        {
            Key = key;
            FrequencyPercent = frequencyPercent;
            PayoutMultiplier = payoutMultiplier;
        }

        public TierRow Clone() { return new TierRow(Key, FrequencyPercent, PayoutMultiplier); }
    }

    public class RtpConfig
    {
        public double TargetRtpPercent;
        public List<TierRow> Tiers;

        public RtpConfig(double target, List<TierRow> tiers)
        {
            TargetRtpPercent = target;
            Tiers = tiers;
        }

        public double Payout(TierKey key)
        {
            for (int i = 0; i < Tiers.Count; i++)
                if (Tiers[i].Key == key) return Tiers[i].PayoutMultiplier ?? 0;
            return 0;
        }
    }

    public class PayoutRow
    {
        public string Label;
        public Sym? Symbol;
        public double Payout;
        public PayoutRow(string label, Sym? symbol, double payout) { Label = label; Symbol = symbol; Payout = payout; }
    }

    public class GameConfig
    {
        public string Id, Name, Description;
        public double MinBet, MaxBet;
        public List<PayoutRow> Paytable;
        public double[] BetLevels;
    }

    public class SpinResult
    {
        /// <summary>3 reels, each [above, payline, below]</summary>
        public Sym[][] Reels;
        public Sym[] LineSymbols;
        public TierKey? WinTierKey;
        /// <summary>total pay as a multiple of the bet (combination pay × wild multiplier)</summary>
        public double Multiplier;
        /// <summary>combined 10X / 3X wild multiplier on the line (1 = none)</summary>
        public int WildMultiplier;
        /// <summary>which reels' payline symbols are part of the win (all false on a loss)</summary>
        public bool[] WinningReels;
        /// <summary>reels that stop between two symbols, leaving their payline spot empty (losses only)</summary>
        public bool[] HalfStopReels;
        public double WinAmount;
        public double Balance;
        public bool Forced;
        /// <summary>A Player Reward free spin: the reward it pays (sent with the spin log), else null.</summary>
        public string RewardId;

        public SpinResult ShallowCopy() { return (SpinResult)MemberwiseClone(); }
    }

    /// <summary>Where the admin-saved RTP config lives (PlayerPrefs in Unity, memory in tests).</summary>
    public interface IConfigStore
    {
        string Load(string key);
        void Save(string key, string value);
    }

    public class MemoryConfigStore : IConfigStore
    {
        private readonly Dictionary<string, string> _values = new Dictionary<string, string>();
        public string Load(string key) { string v; return _values.TryGetValue(key, out v) ? v : null; }
        public void Save(string key, string value) { _values[key] = value; }
    }

    // ---------------------------------------------------------------------------------------------
    // House rules shared by every slot's RTP config (port of shared/rtpRules.ts).
    // ---------------------------------------------------------------------------------------------
    public static class RtpRules
    {
        public const double DefaultSlotTargetRtpPercent = 90;
        public const double MaxSlotTargetRtpPercent = 90;

        public static double CapTargetRtp(double target)
        {
            if (double.IsNaN(target) || double.IsInfinity(target)) return DefaultSlotTargetRtpPercent;
            return Math.Max(1, Math.Min(MaxSlotTargetRtpPercent, target));
        }

        /// <summary>Every pay is a whole-number multiple of the bet (at least 1x).</summary>
        public static double WholeX(double x)
        {
            return Math.Max(1, Math.Round(x, MidpointRounding.AwayFromZero));
        }

        /// <summary>Re-fits tier frequencies (never the pays) so computeRtp hits target, by searching
        /// the scale factor passed to rescale.</summary>
        public static List<TierRow> FitFrequencies(
            List<TierRow> tiers,
            Func<List<TierRow>, double> computeRtp,
            Func<List<TierRow>, double, List<TierRow>> rescale,
            double target)
        {
            double lo = 0, hi = 1;
            for (int i = 0; i < 40 && computeRtp(rescale(tiers, hi)) < target; i++) hi *= 2;
            List<TierRow> best = rescale(tiers, hi);
            for (int i = 0; i < 60; i++)
            {
                double mid = (lo + hi) / 2;
                List<TierRow> candidate = rescale(tiers, mid);
                double rtp = computeRtp(candidate);
                best = candidate;
                if (Math.Abs(rtp - target) < 0.001) break;
                if (rtp < target) lo = mid; else hi = mid;
            }
            return best;
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Player Rewards (port of shared/playerReward.ts): a reward paid out as free spins whose wins
    // add up to the reward.
    // ---------------------------------------------------------------------------------------------
    public class PlayerReward
    {
        public string Id;
        public int AmountCents;
        public PlayerReward(string id, int amountCents) { Id = id; AmountCents = amountCents; }
    }

    public class RewardSpinState
    {
        public int Left, Total;
        public RewardSpinState(int left, int total) { Left = left; Total = total; }
    }

    public class RewardFreeSpins
    {
        public const int Count = 5;
        public string RewardId;
        public int Total, Left;
        private readonly List<SpinResult> _outcomes = new List<SpinResult>();
        private readonly List<int> _extraCents = new List<int>();

        public static RewardFreeSpins Plan(PlayerReward reward, Func<SpinResult> sample)
        {
            var run = new RewardFreeSpins { RewardId = reward.Id };
            int target = reward.AmountCents, paid = 0;
            var winCents = new List<int>();
            for (int i = 0; i < Count; i++)
            {
                SpinResult pick = sample();
                int cents = (int)Math.Round(pick.WinAmount * 100);
                for (int tries = 0; tries < 500 && paid + cents > target; tries++)
                {
                    pick = sample();
                    cents = (int)Math.Round(pick.WinAmount * 100);
                }
                if (paid + cents > target) cents = 0;
                paid += cents;
                run._outcomes.Add(pick);
                run._extraCents.Add(0);
                winCents.Add(cents);
            }
            for (int i = run._outcomes.Count - 1; i >= 0; i--)
            {
                if (run._outcomes[i].WinAmount > 0) { run._extraCents[i] = Math.Max(0, target - paid); break; }
            }
            run.Total = run.Left = run._outcomes.Count;
            return run;
        }

        public SpinResult Next(out int extraCents)
        {
            extraCents = 0;
            if (Left <= 0) return null;
            int index = Total - Left;
            Left--;
            extraCents = _extraCents[index];
            return _outcomes[index];
        }
    }

    // ---------------------------------------------------------------------------------------------
    // The game engine (port of games/mega10x/api.ts).
    // ---------------------------------------------------------------------------------------------
    public class Mega10xEngine
    {
        public const string GameId = "mega-10x-pay";
        public const string RtpConfigStorageKey = "texas-slots-mega10xpay-rtp-config";
        public const double DefaultTargetRtpPercent = RtpRules.DefaultSlotTargetRtpPercent;

        public static readonly Sym[] DisplaySymbols =
        {
            Sym.TEN_X, Sym.THREE_X, Sym.SEVEN, Sym.SEVEN_BAR, Sym.TRIPLE_BAR, Sym.DOUBLE_BAR, Sym.SINGLE_BAR, Sym.CHERRY
        };

        public static readonly double[] BetLevels = { 0.05, 0.1, 0.25, 0.5, 1, 1.5, 2, 2.5, 3, 4, 5 };

        private static readonly HashSet<Sym> BarFamily = new HashSet<Sym> { Sym.SINGLE_BAR, Sym.DOUBLE_BAR, Sym.TRIPLE_BAR, Sym.SEVEN_BAR };
        private static readonly HashSet<Sym> SevenFamily = new HashSet<Sym> { Sym.SEVEN, Sym.SEVEN_BAR };
        private static readonly HashSet<Sym> SingleOrSevenBar = new HashSet<Sym> { Sym.SINGLE_BAR, Sym.SEVEN_BAR };

        /// <summary>Static reference paytable for the rules popup (display only).</summary>
        public static readonly List<PayoutRow> ReferencePaytable = new List<PayoutRow>
        {
            new PayoutRow("10X PAY x3", Sym.TEN_X, 5000),
            new PayoutRow("3X PAY x3", Sym.THREE_X, 2000),
            new PayoutRow("CHERRY x3", Sym.CHERRY, 64),
            new PayoutRow("7 x3", Sym.SEVEN, 15),
            new PayoutRow("7-BAR x3", Sym.SEVEN_BAR, 10),
            new PayoutRow("1 CHERRY (anywhere on the line)", null, 10),
            new PayoutRow("TRIPLE BAR x3", Sym.TRIPLE_BAR, 8),
            new PayoutRow("Any 3 (7 / 7-BAR mixed)", null, 8),
            new PayoutRow("DOUBLE BAR x3", Sym.DOUBLE_BAR, 6),
            new PayoutRow("Any 3 (SINGLE/DOUBLE/TRIPLE BAR / 7-BAR mixed)", null, 6),
            new PayoutRow("SINGLE BAR x3", Sym.SINGLE_BAR, 4),
            new PayoutRow("Any 3 (SINGLE BAR / 7-BAR mixed)", null, 4),
            new PayoutRow("2 CHERRY on the line", null, 2),
            new PayoutRow("10X / 3X on the line (pays its multiplier)", null, 1),
        };

        /// <summary>The live odds this game shipped with (paytableConfig.ts DEFAULT_CONFIGS["mega-10x-pay"]).</summary>
        private static List<TierRow> BaseTiers()
        {
            return new List<TierRow>
            {
                new TierRow(TierKey.loss, 87.4381, null),
                new TierRow(TierKey.oneCherry, 1.5, 10),
                new TierRow(TierKey.twoCherry, 34.0, 2),
                new TierRow(TierKey.cherry, 0.125, 64),
                new TierRow(TierKey.singleBar, 6.0, 4),
                new TierRow(TierKey.doubleBar, 1.333, 6),
                new TierRow(TierKey.tripleBar, 0.75, 8),
                new TierRow(TierKey.sevenBar, 0.5, 10),
                new TierRow(TierKey.seven, 0.2667, 15),
                new TierRow(TierKey.any3BarFamilyMix, 1.333, 6),
                new TierRow(TierKey.any3SingleBarSevenBar, 1.25, 4),
                new TierRow(TierKey.any3SevenSevenBar, 0.5, 8),
                new TierRow(TierKey.threeX, 0.003, 2000),
                new TierRow(TierKey.tenX, 0.0012, 5000),
                new TierRow(TierKey.anyWild, 3.0, 1),
            };
        }

        /// <summary>10X Pay / 3X Pay are wild: they stand in for any symbol except CHERRY and multiply the win.</summary>
        private static int WildMultiplierOf(Sym s)
        {
            if (s == Sym.TEN_X) return 10;
            if (s == Sym.THREE_X) return 3;
            return 1;
        }

        private static bool IsWild(Sym s) { return s == Sym.TEN_X || s == Sym.THREE_X; }

        /// <summary>What a wild can stand in for.</summary>
        private static readonly Sym[] Substitutes = { Sym.SEVEN, Sym.SEVEN_BAR, Sym.TRIPLE_BAR, Sym.DOUBLE_BAR, Sym.SINGLE_BAR };

        /// <summary>How often a winning spin lands with wilds on its line, by combined multiplier (percent of winning spins).</summary>
        public static readonly int[] WildOddsMultiplier = { 3, 10, 9, 30, 100 };
        public static readonly double[] WildOddsPercent = { 8, 2, 0.4, 0.2, 0.05 };

        /// <summary>How a loss shows: how many reels stop between two symbols, as a percent of losses.</summary>
        private static readonly int[] LossHalfStopCount = { 1, 2, 3 };
        private static readonly double[] LossHalfStopPercent = { 60, 30, 10 };

        /// <summary>Symbols that can sit on the payline next to an empty spot without making a win.</summary>
        private static readonly Sym[] LossLineSymbols = DisplaySymbols.Where(s => s != Sym.CHERRY && !IsWild(s)).ToArray();

        /// <summary>The specific symbol each exact "3 of a kind" tier requires.</summary>
        private static readonly Dictionary<TierKey, Sym> TierSymbol = new Dictionary<TierKey, Sym>
        {
            { TierKey.tenX, Sym.TEN_X }, { TierKey.threeX, Sym.THREE_X }, { TierKey.cherry, Sym.CHERRY },
            { TierKey.seven, Sym.SEVEN }, { TierKey.sevenBar, Sym.SEVEN_BAR }, { TierKey.tripleBar, Sym.TRIPLE_BAR },
            { TierKey.doubleBar, Sym.DOUBLE_BAR }, { TierKey.singleBar, Sym.SINGLE_BAR },
        };

        private static readonly Dictionary<Sym, TierKey> SymbolTier = TierSymbol.ToDictionary(kv => kv.Value, kv => kv.Key);

        private readonly Random _rng;
        private readonly IConfigStore _store;
        private string _cachedRaw;
        private bool _hasCache;
        private RtpConfig _cachedConfig;
        private readonly Dictionary<string, LineTable> _lineTables = new Dictionary<string, LineTable>();
        private RewardFreeSpins _rewardRun;

        /// <summary>A Player Reward waiting to be claimed on the next paid spin (set by a backend integration).</summary>
        public PlayerReward PendingReward;

        public Mega10xEngine(IConfigStore store, Random rng)
        {
            _store = store ?? new MemoryConfigStore();
            _rng = rng ?? new Random();
        }

        // --- RTP config -------------------------------------------------------------------------

        public RtpConfig GetDefaultConfig()
        {
            return ApplyHouseRules(new RtpConfig(DefaultTargetRtpPercent, BaseTiers()));
        }

        /// <summary>The saved config (or the default) with the house rules applied, cached per stored string.</summary>
        public RtpConfig GetRtpConfig()
        {
            string raw = null;
            try { raw = _store.Load(RtpConfigStorageKey); } catch { raw = null; }
            if (_hasCache && raw == _cachedRaw) return _cachedConfig;
            _cachedRaw = raw;
            _hasCache = true;
            RtpConfig parsed = raw == null ? null : ParseConfig(raw);
            _cachedConfig = parsed == null ? GetDefaultConfig() : ApplyHouseRules(parsed);
            return _cachedConfig;
        }

        /// <summary>Persists a new RTP config; takes effect on the very next spin.</summary>
        public void SetRtpConfig(RtpConfig config)
        {
            try { _store.Save(RtpConfigStorageKey, SerializeConfig(config)); } catch { }
        }

        private RtpConfig ApplyHouseRules(RtpConfig config)
        {
            double target = RtpRules.CapTargetRtp(config.TargetRtpPercent);
            var missing = BaseTiers().Where(b => !config.Tiers.Any(t => t.Key == b.Key)).ToList();
            List<TierRow> tiers = missing.Count > 0
                ? RescaleTiers(config.Tiers.Concat(missing).ToList(), 1)
                : config.Tiers;
            var whole = new RtpConfig(target, tiers.Select(r => r.PayoutMultiplier == null
                ? r.Clone()
                : new TierRow(r.Key, r.FrequencyPercent, RtpRules.WholeX(r.PayoutMultiplier.Value))).ToList());
            if (Math.Abs(ComputeRtpPercent(whole) - target) < 0.05) return whole;
            whole.Tiers = RtpRules.FitFrequencies(
                whole.Tiers,
                rows => ComputeRtpPercent(new RtpConfig(target, rows)),
                RescaleTiers,
                target);
            return whole;
        }

        /// <summary>Σ frequency × pay × that tier's average wild multiplier: exactly what spins pay on average.</summary>
        public double ComputeRtpPercent(RtpConfig config)
        {
            double sum = 0;
            foreach (var t in config.Tiers)
            {
                if (t.PayoutMultiplier == null) continue;
                sum += (t.FrequencyPercent / 100) * t.PayoutMultiplier.Value * WildFactor(config, t.Key);
            }
            return sum * 100;
        }

        /// <summary>Scales every paying tier's frequency by scale (clamped at 0); loss absorbs the rest.</summary>
        public static List<TierRow> RescaleTiers(List<TierRow> tiers, double scale)
        {
            var scaled = tiers.Select(t => t.PayoutMultiplier != null
                ? new TierRow(t.Key, Math.Max(0, t.FrequencyPercent * scale), t.PayoutMultiplier)
                : t.Clone()).ToList();
            double nonLoss = scaled.Where(t => t.Key != TierKey.loss).Sum(t => t.FrequencyPercent);
            foreach (var t in scaled)
                if (t.Key == TierKey.loss) t.FrequencyPercent = Math.Max(0, 100 - nonLoss);
            return scaled;
        }

        // --- Win-line logic ---------------------------------------------------------------------

        /// <summary>The tier a wild-free line lands in, or null for no win.</summary>
        private static TierKey? PlainTier(Sym s1, Sym s2, Sym s3)
        {
            if (s1 == s2 && s2 == s3)
            {
                TierKey exact;
                if (SymbolTier.TryGetValue(s1, out exact)) return exact;
            }
            int cherries = (s1 == Sym.CHERRY ? 1 : 0) + (s2 == Sym.CHERRY ? 1 : 0) + (s3 == Sym.CHERRY ? 1 : 0);
            if (cherries == 1) return TierKey.oneCherry;
            if (cherries == 2) return TierKey.twoCherry;
            if (IsAny3SevenFamily(s1, s2, s3)) return TierKey.any3SevenSevenBar;
            if (IsAny3SingleSevenBarMix(s1, s2, s3)) return TierKey.any3SingleBarSevenBar;
            if (IsAny3BarFamilyMix(s1, s2, s3)) return TierKey.any3BarFamilyMix;
            return null;
        }

        private static bool IsAny3SevenFamily(Sym a, Sym b, Sym c)
        {
            if (!SevenFamily.Contains(a) || !SevenFamily.Contains(b) || !SevenFamily.Contains(c)) return false;
            return !(a == b && b == c);
        }

        private static bool IsAny3SingleSevenBarMix(Sym a, Sym b, Sym c)
        {
            if (!SingleOrSevenBar.Contains(a) || !SingleOrSevenBar.Contains(b) || !SingleOrSevenBar.Contains(c)) return false;
            return !(a == b && b == c);
        }

        private static bool IsAny3BarFamilyMix(Sym a, Sym b, Sym c)
        {
            if (!BarFamily.Contains(a) || !BarFamily.Contains(b) || !BarFamily.Contains(c)) return false;
            if (a == b && b == c) return false;
            return !IsAny3SingleSevenBarMix(a, b, c);
        }

        private class LineResult
        {
            public List<TierKey> Tiers;
            public int Multiplier;
            public bool[] Winning;
        }

        /// <summary>Scores one payline under the wild rules, against payout (the live config's pays).</summary>
        private static LineResult EvaluateLine(Sym[] line, Func<TierKey, double> payout)
        {
            bool[] wilds = { IsWild(line[0]), IsWild(line[1]), IsWild(line[2]) };
            int wildCount = (wilds[0] ? 1 : 0) + (wilds[1] ? 1 : 0) + (wilds[2] ? 1 : 0);
            if (wildCount == 0)
            {
                TierKey? tier = PlainTier(line[0], line[1], line[2]);
                if (tier == null) return null;
                return new LineResult { Tiers = new List<TierKey> { tier.Value }, Multiplier = 1, Winning = CherryAware(tier.Value, line, wilds) };
            }
            if (wildCount == 3)
            {
                // 3 of the same wild is its own top prize; a mixed all-wild line pays as 3X Pay.
                TierKey top = line.All(s => s == Sym.TEN_X) ? TierKey.tenX : TierKey.threeX;
                return new LineResult { Tiers = new List<TierKey> { top }, Multiplier = 1, Winning = new[] { true, true, true } };
            }

            // Try every substitution for the wild positions and keep the best-paying reading(s).
            double best = 0;
            var tiers = new List<TierKey>();
            var positions = new List<int>();
            for (int i = 0; i < 3; i++) if (wilds[i]) positions.Add(i);
            var choices = new List<Sym[]>();
            if (positions.Count == 1)
            {
                foreach (var a in Substitutes) choices.Add(new[] { a });
            }
            else
            {
                foreach (var a in Substitutes)
                    foreach (var b in Substitutes)
                        choices.Add(new[] { a, b });
            }
            var read = new Sym[3];
            foreach (var choice in choices)
            {
                read[0] = line[0]; read[1] = line[1]; read[2] = line[2];
                for (int i = 0; i < positions.Count; i++) read[positions[i]] = choice[i];
                TierKey? tier = PlainTier(read[0], read[1], read[2]);
                if (tier == null) continue;
                double pay = payout(tier.Value);
                if (pay > best)
                {
                    best = pay;
                    tiers = new List<TierKey> { tier.Value };
                }
                else if (pay == best && pay > 0 && !tiers.Contains(tier.Value))
                {
                    tiers.Add(tier.Value);
                }
            }
            // No combination: a wild on the line still pays its own multiplier.
            if (best <= 0) tiers = new List<TierKey> { TierKey.anyWild };
            if (payout(tiers[0]) <= 0) return null;
            int multiplier = WildMultiplierOf(line[0]) * WildMultiplierOf(line[1]) * WildMultiplierOf(line[2]);
            return new LineResult { Tiers = tiers, Multiplier = multiplier, Winning = CherryAware(tiers[0], line, wilds) };
        }

        /// <summary>What a full payline pays (× the bet) under config's pays, wilds included; 0 for no win.
        /// Used by the tests to check that every landed line pays exactly what the spin paid.</summary>
        public static double ScoreLine(Sym[] line, RtpConfig config, out int wildMultiplier, out bool[] winningReels)
        {
            LineResult r = EvaluateLine(line, config.Payout);
            wildMultiplier = r == null ? 1 : r.Multiplier;
            winningReels = r == null ? new[] { false, false, false } : r.Winning;
            return r == null ? 0 : config.Payout(r.Tiers[0]) * r.Multiplier;
        }

        /// <summary>Cherry-count wins are made by the cherries (and any wilds) alone; every other win uses all 3 reels.</summary>
        private static bool[] CherryAware(TierKey tier, Sym[] line, bool[] wilds)
        {
            if (tier == TierKey.anyWild) return new[] { wilds[0], wilds[1], wilds[2] };
            if (tier != TierKey.oneCherry && tier != TierKey.twoCherry) return new[] { true, true, true };
            var w = new bool[3];
            for (int i = 0; i < 3; i++) w[i] = line[i] == Sym.CHERRY || wilds[i];
            return w;
        }

        private class LineTable
        {
            /// <summary>(tier, multiplier) → every line that pays exactly that</summary>
            public readonly Dictionary<long, List<Sym[]>> ByOutcome = new Dictionary<long, List<Sym[]>>();
        }

        private static long OutcomeKey(TierKey tier, int multiplier) { return (long)tier * 100000L + multiplier; }

        /// <summary>Every one of the 8³ paylines, scored once per set of pays (cached by the pays).</summary>
        private LineTable GetLineTable(RtpConfig config)
        {
            var sb = new StringBuilder();
            foreach (var t in config.Tiers)
            {
                sb.Append(t.Key).Append(':');
                sb.Append(t.PayoutMultiplier.HasValue ? t.PayoutMultiplier.Value.ToString("R", CultureInfo.InvariantCulture) : "null");
                sb.Append(',');
            }
            string cacheKey = sb.ToString();
            LineTable cached;
            if (_lineTables.TryGetValue(cacheKey, out cached)) return cached;

            Func<TierKey, double> payout = config.Payout;
            var table = new LineTable();
            foreach (var s1 in DisplaySymbols)
                foreach (var s2 in DisplaySymbols)
                    foreach (var s3 in DisplaySymbols)
                    {
                        var line = new[] { s1, s2, s3 };
                        LineResult result = EvaluateLine(line, payout);
                        if (result == null) continue;
                        foreach (var tier in result.Tiers)
                        {
                            long key = OutcomeKey(tier, result.Multiplier);
                            List<Sym[]> list;
                            if (!table.ByOutcome.TryGetValue(key, out list))
                            {
                                list = new List<Sym[]>();
                                table.ByOutcome[key] = list;
                            }
                            list.Add(line);
                        }
                    }
            _lineTables[cacheKey] = table;
            return table;
        }

        /// <summary>Whether tier can land with this wild multiplier at all.</summary>
        private bool CanLand(RtpConfig config, TierKey tier, int multiplier)
        {
            if (multiplier != 1 && (tier == TierKey.tenX || tier == TierKey.threeX)) return false;
            return GetLineTable(config).ByOutcome.ContainsKey(OutcomeKey(tier, multiplier));
        }

        /// <summary>The wild multipliers tier can pay, with their chances (summing to 1).</summary>
        private List<KeyValuePair<int, double>> MultiplierChances(RtpConfig config, TierKey tier)
        {
            var landable = new List<int>();
            for (int i = 0; i < WildOddsMultiplier.Length; i++)
                if (CanLand(config, tier, WildOddsMultiplier[i])) landable.Add(i);

            var result = new List<KeyValuePair<int, double>>();
            if (tier == TierKey.anyWild)
            {
                double total = landable.Sum(i => WildOddsPercent[i]);
                foreach (int i in landable) result.Add(new KeyValuePair<int, double>(WildOddsMultiplier[i], WildOddsPercent[i] / total));
                return result;
            }
            double wildChance = landable.Sum(i => WildOddsPercent[i] / 100);
            result.Add(new KeyValuePair<int, double>(1, 1 - wildChance));
            foreach (int i in landable) result.Add(new KeyValuePair<int, double>(WildOddsMultiplier[i], WildOddsPercent[i] / 100));
            return result;
        }

        /// <summary>A tier's average wild multiplier (used by the RTP).</summary>
        private double WildFactor(RtpConfig config, TierKey tier)
        {
            double sum = MultiplierChances(config, tier).Sum(o => o.Value * o.Key);
            return (sum == 0 || double.IsNaN(sum)) ? 1 : sum;
        }

        private int RollWildMultiplier(RtpConfig config, TierKey tier)
        {
            var chances = MultiplierChances(config, tier);
            double roll = _rng.NextDouble();
            foreach (var o in chances)
            {
                roll -= o.Value;
                if (roll < 0) return o.Key;
            }
            return chances.Count > 0 ? chances[chances.Count - 1].Key : 1;
        }

        private T Pick<T>(IList<T> list) { return list[_rng.Next(list.Count)]; }

        private Sym RandomSymbol() { return DisplaySymbols[_rng.Next(DisplaySymbols.Length)]; }

        private Sym[] BuildReel(Sym middle) { return new[] { RandomSymbol(), middle, RandomSymbol() }; }

        /// <summary>A losing spin's payline + which reels half-stop (always at least one).</summary>
        private void BuildLoss(out Sym[] line, out bool[] halfStops)
        {
            double roll = _rng.NextDouble() * 100;
            int count = 1;
            for (int i = 0; i < LossHalfStopCount.Length; i++)
            {
                roll -= LossHalfStopPercent[i];
                if (roll < 0) { count = LossHalfStopCount[i]; break; }
            }
            // Random order of the 3 reels; the first `count` of it half-stop.
            var order = new List<int> { 0, 1, 2 };
            for (int i = order.Count - 1; i > 0; i--)
            {
                int j = _rng.Next(i + 1);
                int tmp = order[i]; order[i] = order[j]; order[j] = tmp;
            }
            halfStops = new bool[3];
            line = new Sym[3];
            for (int i = 0; i < 3; i++)
            {
                halfStops[i] = order.IndexOf(i) < count;
                line[i] = halfStops[i] ? RandomSymbol() : Pick(LossLineSymbols);
            }
        }

        private TierRow RollTier(List<TierRow> tiers)
        {
            double total = tiers.Sum(t => t.FrequencyPercent);
            double roll = _rng.NextDouble() * total;
            foreach (var t in tiers)
            {
                roll -= t.FrequencyPercent;
                if (roll < 0) return t;
            }
            return tiers[tiers.Count - 1];
        }

        private static double Round2(double v) { return Math.Round(v * 100, MidpointRounding.AwayFromZero) / 100; }

        /// <summary>One normal paid spin (bet taken), outcome-first.</summary>
        public SpinResult RollSpin(double betAmount, double currentBalance)
        {
            RtpConfig config = GetRtpConfig();
            LineTable table = GetLineTable(config);
            TierRow tier = RollTier(config.Tiers);

            Sym[] lineSymbols;
            int wildMultiplier = 1;
            bool[] winningReels = { false, false, false };
            bool[] halfStopReels = { false, false, false };
            List<Sym[]> lines = null;
            if (tier.Key == TierKey.tenX || tier.Key == TierKey.threeX)
            {
                Sym s = TierSymbol[tier.Key];
                lines = new List<Sym[]> { new[] { s, s, s } };
            }
            else if (tier.Key != TierKey.loss && tier.PayoutMultiplier != null)
            {
                wildMultiplier = RollWildMultiplier(config, tier.Key);
                table.ByOutcome.TryGetValue(OutcomeKey(tier.Key, wildMultiplier), out lines);
            }
            // No line pays exactly this (only if an admin zeroed a pay): it's a loss.
            bool isLoss = lines == null;
            if (!isLoss)
            {
                lineSymbols = (Sym[])Pick(lines).Clone();
                LineResult evaluated = EvaluateLine(lineSymbols, config.Payout);
                winningReels = evaluated != null ? evaluated.Winning : new[] { true, true, true };
            }
            else
            {
                wildMultiplier = 1;
                BuildLoss(out lineSymbols, out halfStopReels);
            }

            double multiplier = isLoss ? 0 : (tier.PayoutMultiplier ?? 0) * wildMultiplier;
            double winAmount = Round2(multiplier * betAmount);
            return new SpinResult
            {
                Reels = new[] { BuildReel(lineSymbols[0]), BuildReel(lineSymbols[1]), BuildReel(lineSymbols[2]) },
                LineSymbols = lineSymbols,
                WinTierKey = isLoss ? (TierKey?)null : tier.Key,
                Multiplier = multiplier,
                WildMultiplier = wildMultiplier,
                WinningReels = winningReels,
                HalfStopReels = halfStopReels,
                WinAmount = winAmount,
                Balance = Round2(currentBalance - betAmount + winAmount),
                Forced = false,
                RewardId = null,
            };
        }

        // --- Player Rewards ---------------------------------------------------------------------

        /// <summary>The reward free spins still to play, or null when none. While some are left the
        /// next spin is one of them: free, at the bet the reward was claimed at.</summary>
        public RewardSpinState RewardFreeSpinsState()
        {
            return _rewardRun != null && _rewardRun.Left > 0 ? new RewardSpinState(_rewardRun.Left, _rewardRun.Total) : null;
        }

        /// <summary>Resolves one spin. currentBalance is the balance right before it; the returned
        /// Balance has the bet taken and the win added.</summary>
        public SpinResult Spin(double betAmount, double currentBalance)
        {
            // A reward free spin: no bet, its planned result, the reward's odd cents on its win.
            if (_rewardRun != null && _rewardRun.Left > 0)
            {
                RewardFreeSpins run = _rewardRun;
                int extraCents;
                SpinResult planned = run.Next(out extraCents);
                if (run.Left <= 0) _rewardRun = null;
                SpinResult free = planned.ShallowCopy();
                free.WinAmount = Round2(planned.WinAmount + (planned.WinAmount > 0 ? extraCents / 100.0 : 0));
                free.Balance = Round2(currentBalance + free.WinAmount);
                free.RewardId = run.RewardId;
                return free;
            }

            // House hold: this build has no hold configured, so every draw is accepted.
            SpinResult result = RollSpin(betAmount, currentBalance);

            // A Player Reward waiting: claimed now, paid by the free spins that follow this one.
            PlayerReward reward = PendingReward;
            PendingReward = null;
            if (reward != null)
                _rewardRun = RewardFreeSpins.Plan(reward, () => RollSpin(betAmount, 0));
            return result;
        }

        public GameConfig GetGameConfig()
        {
            return new GameConfig
            {
                Id = GameId,
                Name = "Mega 10X Pay",
                Description = "Classic 3-reel, single-payline slot with a 10X/3X pay-multiplier symbol and a cherry bonus",
                MinBet = BetLevels[0],
                MaxBet = BetLevels[BetLevels.Length - 1],
                Paytable = ReferencePaytable,
                BetLevels = (double[])BetLevels.Clone(),
            };
        }

        // --- Config JSON (same shape the web build stored: {targetRtpPercent, tiers:[{key, frequencyPercent, payoutMultiplier}]}) ---

        public static string SerializeConfig(RtpConfig config)
        {
            var sb = new StringBuilder();
            sb.Append("{\"targetRtpPercent\":").Append(config.TargetRtpPercent.ToString("R", CultureInfo.InvariantCulture)).Append(",\"tiers\":[");
            for (int i = 0; i < config.Tiers.Count; i++)
            {
                var t = config.Tiers[i];
                if (i > 0) sb.Append(',');
                sb.Append("{\"key\":\"").Append(t.Key).Append("\",\"frequencyPercent\":")
                  .Append(t.FrequencyPercent.ToString("R", CultureInfo.InvariantCulture))
                  .Append(",\"payoutMultiplier\":")
                  .Append(t.PayoutMultiplier.HasValue ? t.PayoutMultiplier.Value.ToString("R", CultureInfo.InvariantCulture) : "null")
                  .Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        private static readonly Regex TargetRe = new Regex("\"targetRtpPercent\"\\s*:\\s*(-?[0-9.eE+-]+)");
        private static readonly Regex TierRe = new Regex("\\{[^{}]*\\}");
        private static readonly Regex KeyRe = new Regex("\"key\"\\s*:\\s*\"(\\w+)\"");
        private static readonly Regex FreqRe = new Regex("\"frequencyPercent\"\\s*:\\s*(-?[0-9.eE+-]+)");
        private static readonly Regex PayRe = new Regex("\"payoutMultiplier\"\\s*:\\s*(null|-?[0-9.eE+-]+)");

        /// <summary>Parses a saved config; null when it's corrupt (the caller falls back to the default).</summary>
        public static RtpConfig ParseConfig(string json)
        {
            try
            {
                Match target = TargetRe.Match(json);
                if (!target.Success) return null;
                int tiersAt = json.IndexOf("\"tiers\"", StringComparison.Ordinal);
                if (tiersAt < 0) return null;
                var tiers = new List<TierRow>();
                foreach (Match m in TierRe.Matches(json.Substring(tiersAt)))
                {
                    Match key = KeyRe.Match(m.Value), freq = FreqRe.Match(m.Value), pay = PayRe.Match(m.Value);
                    if (!key.Success || !freq.Success) continue;
                    TierKey k;
                    if (!Enum.TryParse(key.Groups[1].Value, out k)) continue;
                    double? p = null;
                    if (pay.Success && pay.Groups[1].Value != "null")
                        p = double.Parse(pay.Groups[1].Value, CultureInfo.InvariantCulture);
                    tiers.Add(new TierRow(k, double.Parse(freq.Groups[1].Value, CultureInfo.InvariantCulture), p));
                }
                if (tiers.Count == 0) return null;
                return new RtpConfig(double.Parse(target.Groups[1].Value, CultureInfo.InvariantCulture), tiers);
            }
            catch
            {
                return null;
            }
        }
    }
}
