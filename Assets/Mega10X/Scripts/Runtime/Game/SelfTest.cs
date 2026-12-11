using System;
using System.Collections;
using System.IO;
using System.Linq;
using System.Text;
using Mega10X.Core;
using UnityEngine;

namespace Mega10X
{
    /// <summary>
    /// Automated play-through, run with:  Mega10XPay.exe -mega10x-selftest [output-folder]
    /// Plays a loss, a multiplied big win (stamp + coin shower), a cherry win, opens the menu and
    /// every info tab, runs autoplay, triggers "Insufficient balance", and checks the window at
    /// other aspect ratios — saving a screenshot at each step and a results.txt, then quits
    /// (exit code 0 = all passed). Any error or exception logged during the run is a failure.
    /// </summary>
    public class SelfTest : MonoBehaviour
    {
        private const string Flag = "-mega10x-selftest";

        private Mega10XPayGame _game;
        private string _outDir;
        private int _failures, _errorsLogged;
        private readonly StringBuilder _report = new StringBuilder();

        public static bool Requested()
        {
            return Environment.GetCommandLineArgs().Contains(Flag);
        }

        private void Awake()
        {
            _game = GetComponent<Mega10XPayGame>();
            var args = Environment.GetCommandLineArgs();
            int at = Array.IndexOf(args, Flag);
            _outDir = at >= 0 && at + 1 < args.Length && !args[at + 1].StartsWith("-")
                ? args[at + 1]
                : Path.Combine(Application.persistentDataPath, "selftest");
            Directory.CreateDirectory(_outDir);
            Application.logMessageReceived += OnLog;
        }

        private void OnDestroy() { Application.logMessageReceived -= OnLog; }

        private void OnLog(string message, string stackTrace, LogType type)
        {
            if (type == LogType.Error || type == LogType.Exception || type == LogType.Assert)
            {
                _errorsLogged++;
                _report.AppendLine("LOGGED " + type + ": " + message);
            }
        }

        private void Check(bool ok, string what)
        {
            string line = (ok ? "PASS  " : "FAIL  ") + what;
            Debug.Log("SELFTEST " + line);
            _report.AppendLine(line);
            if (!ok) _failures++;
        }

        private IEnumerator Shot(string name)
        {
            yield return null;
            yield return new WaitForEndOfFrame();
            ScreenCapture.CaptureScreenshot(Path.Combine(_outDir, name + ".png"));
            yield return null;
            yield return null;
        }

        private IEnumerator Wait(Func<bool> condition, float timeout, string what)
        {
            float until = Time.unscaledTime + timeout;
            while (!condition())
            {
                if (Time.unscaledTime > until)
                {
                    Check(false, "timed out waiting for: " + what);
                    yield break;
                }
                yield return null;
            }
        }

        private static IEnumerator Seconds(float s) { yield return new WaitForSecondsRealtime(s); }

        /// <summary>Rolls (pure logic, instant) until a result matches, for a deterministic scenario.</summary>
        private SpinResult Find(Func<SpinResult, bool> match)
        {
            for (int i = 0; i < 2000000; i++)
            {
                var r = _game.Engine.RollSpin(_game.Bet, _game.Balance);
                if (match(r)) return r;
            }
            throw new Exception("no matching spin found");
        }

        private IEnumerator SpinForced(SpinResult result)
        {
            _game.ForcedNextResult = result;
            _game.RequestSpin();
            yield return Wait(() => _game.IsSpinning, 2, "spin to start");
            yield return Wait(() => !_game.IsSpinning, 15, "spin to finish");
        }

        private IEnumerator Start()
        {
            _report.AppendLine("Mega 10X Pay self-test  " + DateTime.Now.ToString("u") + "  " + Screen.width + "x" + Screen.height + "  " + SystemInfo.graphicsDeviceName);

            yield return Wait(() => _game.IsReady, 30, "game to load");
            yield return Seconds(1.2f); // loading screen fade
            yield return Shot("01_ready");
            Check(Math.Abs(_game.Balance - 1000) < 1e-9, "starts with 1000.00 balance");
            Check(Math.Abs(_game.Bet - 0.05) < 1e-9, "starts at the lowest bet 0.05");

            for (int i = 0; i < 3; i++) _game.ChangeBet(1);
            Check(Math.Abs(_game.Bet - 0.5) < 1e-9, "BET+ x3 raises the bet to 0.50");
            _game.ChangeBet(-1);
            _game.ChangeBet(1);

            // --- a loss: reels half-stop, bet is taken ---
            double before = _game.Balance;
            var loss = Find(r => r.WinTierKey == null);
            yield return SpinForced(loss);
            yield return Seconds(0.3f);
            yield return Shot("02_loss");
            Check(Math.Abs(_game.Balance - (before - 0.5)) < 1e-9, "a loss takes exactly the bet (" + _game.Balance.ToString("F2") + ")");
            Check(_game.WinAmount == 0, "WIN shows 0.00 after a loss");

            // --- a big multiplied win: stamp, coin shower, glow, count-up ---
            before = _game.Balance;
            var big = Find(r => r.WildMultiplier >= 10 && r.WinAmount >= _game.Bet * 20);
            _game.ForcedNextResult = big;
            _game.RequestSpin();
            yield return Wait(() => _game.IsCelebrating, 10, "the multiplier stamp");
            yield return Seconds(0.2f);
            yield return Shot("03_multiplier_stamp");
            yield return Wait(() => !_game.IsSpinning, 10, "big win spin to finish");
            yield return Seconds(0.5f);
            yield return Shot("04_coin_shower");
            yield return Wait(() => !_game.IsCelebrating, 10, "celebrations to end");
            yield return Wait(() => Math.Abs(_game.ShownBalance - _game.Balance) < 1e-9, 5, "balance count-up");
            yield return Shot("05_win_glow");
            Check(Math.Abs(_game.WinAmount - big.WinAmount) < 1e-9, "WIN = " + big.WinAmount.ToString("F2") + " (" + big.WinTierKey + " x" + big.WildMultiplier + ")");
            Check(Math.Abs(_game.Balance - Math.Round((before - 0.5 + big.WinAmount) * 100) / 100) < 1e-9, "balance = before - bet + win after counting up");

            // --- a cherry win: only the cherry reel glows ---
            var cherry = Find(r => r.WinTierKey == TierKey.oneCherry && r.WildMultiplier == 1);
            yield return SpinForced(cherry);
            yield return Seconds(0.6f);
            yield return Shot("06_cherry_win");
            Check(Math.Abs(_game.WinAmount - cherry.WinAmount) < 1e-9, "1 Cherry pays " + cherry.WinAmount.ToString("F2"));

            // --- menu ---
            _game.ToggleMenu();
            yield return Shot("07_menu");
            Check(_game.MenuOpen, "Menu key opens the menu");
            _game.ToggleMenu();
            Check(!_game.MenuOpen, "Menu key closes it again");

            // --- info popup, all three tabs ---
            _game.OpenInfo();
            yield return null;
            var info = FindAnyObjectByType<InfoScreen>();
            Check(info != null, "Info opens the rules popup");
            if (info != null)
            {
                yield return Shot("08_info_paytable");
                info.ShowStep(1);
                yield return Shot("09_info_payline");
                info.ShowStep(2);
                yield return Shot("10_info_controls");
                info.Close();
                yield return null;
                Check(!_game.InfoOpen, "OK/close shuts the popup");
            }

            // --- autoplay ---
            int spins = 0;
            SpinResult last = _game.LastResult;
            _game.SetAutoplay(true);
            float until = Time.unscaledTime + 40;
            while (spins < 4 && Time.unscaledTime < until)
            {
                if (_game.LastResult != last) { spins++; last = _game.LastResult; }
                yield return null;
            }
            _game.SetAutoplay(false);
            yield return Wait(() => !_game.IsSpinning, 10, "autoplay to stop");
            Check(spins >= 4, "autoplay keeps spinning on its own (" + spins + " spins)");

            // --- insufficient balance ---
            _game.SetBalanceForTest(0.01);
            _game.RequestSpin();
            yield return null;
            yield return Shot("11_insufficient_balance");
            Check(_game.ErrorMessage == "Insufficient balance", "a bet above the balance shows \"Insufficient balance\"");
            Check(!_game.IsSpinning, "and doesn't spin");

            // --- other screen shapes (phone landscape, tablet) ---
            if (!Application.isEditor)
            {
                Screen.SetResolution(1300, 600, FullScreenMode.Windowed);
                yield return Seconds(0.8f);
                yield return Shot("12_phone_landscape");
                Screen.SetResolution(1024, 768, FullScreenMode.Windowed);
                yield return Seconds(0.8f);
                yield return Shot("13_tablet_4x3");
            }

            Check(_errorsLogged == 0, "no errors or exceptions logged (" + _errorsLogged + ")");
            _report.AppendLine(_failures == 0 ? "ALL PASSED" : _failures + " FAILED");
            File.WriteAllText(Path.Combine(_outDir, "results.txt"), _report.ToString());
            Debug.Log("SELFTEST DONE: " + (_failures == 0 ? "ALL PASSED" : _failures + " FAILED") + " -> " + _outDir);
            yield return Seconds(0.3f);
            Application.Quit(_failures == 0 ? 0 : 1);
        }
    }
}
