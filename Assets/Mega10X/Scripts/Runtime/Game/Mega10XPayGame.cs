using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Mega10X.Core;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace Mega10X
{
    /// <summary>
    /// Mega 10X Pay: boots the UI, loads the art, and runs the game (port of Mega10XPayGame.tsx).
    /// Drop this on one GameObject in an otherwise empty scene; everything else is built at runtime.
    /// </summary>
    public class Mega10XPayGame : MonoBehaviour
    {
        [Header("Player")]
        [Tooltip("Demo balance the player starts with.")]
        public double StartingBalance = 1000;

        [Header("Backend (optional)")]
        [Tooltip("Base URL of the admin backend (e.g. https://example.com). Empty = spins aren't logged.")]
        public string ApiBaseUrl = "";

        [Header("Performance")]
        [Tooltip("Frame cap while idle; lifted to the display's full rate while reels spin or a win celebrates.")]
        public int IdleMaxFps = 30;

        private const float WinGlowMinDisplay = 2f;
        /// <summary>A win at least this many times the bet gets the coin shower.</summary>
        private const double CoinShowerMinX = 20;
        private const float LogoTop = -4f, LogoHeight = 82f, LogoAspect = 809f / 250f;
        private const float BgArtWidth = 1024f;
        private static readonly float ControllerLeft = Mathf.Round(131f / BgArtWidth * SlotScene.CanvasWidth);
        private static readonly float ControllerWidth = Mathf.Round((902f - 131f + 1f) / BgArtWidth * SlotScene.CanvasWidth);
        private const float ControllerHeight = 73f;

        public const string ResourceRoot = "Mega10X/";
        public static readonly Dictionary<Sym, string> SymbolFiles = new Dictionary<Sym, string>
        {
            { Sym.TEN_X, "10x" }, { Sym.THREE_X, "3x" }, { Sym.SEVEN, "7" }, { Sym.SEVEN_BAR, "7Bar" },
            { Sym.TRIPLE_BAR, "TripleBar" }, { Sym.DOUBLE_BAR, "doubleBar" }, { Sym.SINGLE_BAR, "singleBar" }, { Sym.CHERRY, "cherry" },
        };

        // --- services & views ---
        private Mega10xEngine _engine;
        private SoundEngine _sound;
        private RectTransform _canvasRoot, _backdropRoot, _card, _overlay;
        private SlotScene _scene;
        private LoadingScreen _loading;
        private Dictionary<Sym, Sprite> _symbols;
        private Sprite _bgSprite, _gameBgSprite, _logoSprite;

        // --- game state ---
        private double _balance, _winAmount;
        private double[] _betLevels;
        private int _betIndex;
        private bool _ready, _spinning, _spinLock, _autoplay, _menuOpen;
        private bool _celebrating;
        private int _celebrationId;
        private bool _winGlowActive;
        private float _winGlowStart;
        private RewardSpinState _rewardSpins;
        private Coroutine _loadRoutine;

        // balance count-up
        private double _shownBalance, _countFrom, _countTo;
        private float _countStart, _countDuration;
        private bool _counting;

        // auto-spin timers (seconds the start condition has held)
        private float _autoSince = -1, _rewardSince = -1;

        // --- UI refs ---
        private BevelButtonFactory.Bevel _menuBtn, _betDownBtn, _betUpBtn, _autoBtn, _spinBtn;
        private Text _spinLabel, _balanceText;
        private Image _balanceGlow;
        private GameObject _errorRoot, _rewardBadge, _loadingReels;
        private Text _errorText, _rewardText;
        private GameMenu _menu;
        private InfoScreen _info;
        private RectTransform _logo, _shine;
        private string _shownBalanceText;

        // --- read by the self-test ---
        public bool IsReady { get { return _ready; } }
        public bool IsSpinning { get { return _spinning || _spinLock; } }
        public bool IsCelebrating { get { return _celebrating; } }
        public double Balance { get { return _balance; } }
        public double ShownBalance { get { return _shownBalance; } }
        public double Bet { get { return _betLevels[_betIndex]; } }
        public double WinAmount { get { return _winAmount; } }
        public bool Autoplay { get { return _autoplay; } }
        public string ErrorMessage { get { return _errorRoot != null && _errorRoot.activeSelf ? _errorText.text : null; } }
        public bool InfoOpen { get { return _info != null; } }
        public bool MenuOpen { get { return _menuOpen; } }
        public Mega10xEngine Engine { get { return _engine; } }
        public SpinResult LastResult { get; private set; }
        /// <summary>Test hook: the next spin lands this result instead of rolling one.</summary>
        public SpinResult ForcedNextResult;

        private static double Round2(double v) { return Math.Round(v * 100, MidpointRounding.AwayFromZero) / 100; }

        // ==========================================================================================
        // Boot & loading
        // ==========================================================================================

        private void Start()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = IdleMaxFps;
            EnsureEventSystem();

            _engine = new Mega10xEngine(new PlayerPrefsConfigStore(), null);
            _betLevels = _engine.GetGameConfig().BetLevels;
            _betIndex = 0;
            _balance = _shownBalance = StartingBalance;
            _sound = gameObject.AddComponent<SoundEngine>();

            BuildCanvas();
            _logoSprite = Resources.Load<Sprite>(ResourceRoot + "UI/logo");
            _loading = LoadingScreen.Create(_overlay, _logoSprite, RetryLoad, OnLoadingDone);
            _loadRoutine = StartCoroutine(LoadGame());

            if (SelfTest.Requested()) gameObject.AddComponent<SelfTest>();
        }

        private static void EnsureEventSystem()
        {
            if (FindAnyObjectByType<EventSystem>() != null) return;
            var es = new GameObject("EventSystem", typeof(EventSystem), typeof(StandaloneInputModule));
            DontDestroyOnLoad(es);
        }

        private void BuildCanvas()
        {
            var go = new GameObject("Mega10XPay UI", typeof(RectTransform), typeof(Canvas), typeof(CanvasScaler), typeof(GraphicRaycaster));
            go.layer = Ui.UILayer;
            go.transform.SetParent(transform, false);
            var canvas = go.GetComponent<Canvas>();
            canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            // The 1322×605 game card always fits the screen (the web build's fitScale + fillViewport).
            var scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(SlotScene.CanvasWidth, SlotScene.CanvasHeight);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.Expand;
            scaler.referencePixelsPerUnit = 100;
            _canvasRoot = (RectTransform)go.transform;

            _backdropRoot = Ui.Rect("Backdrop", _canvasRoot).Stretch();
            Ui.Image("Black", _backdropRoot, ProcSprites.White, Color.black).rectTransform.Stretch();

            _card = Ui.Rect("GameCard", _canvasRoot);
            _card.anchorMin = _card.anchorMax = new Vector2(0.5f, 0.5f);
            _card.pivot = new Vector2(0.5f, 0.5f);
            _card.sizeDelta = new Vector2(SlotScene.CanvasWidth, SlotScene.CanvasHeight);
            _card.anchoredPosition = Vector2.zero;
            _card.gameObject.AddComponent<RectMask2D>(); // overflow-hidden, like the web card

            _overlay = Ui.Rect("Overlay", _canvasRoot).Stretch();
        }

        private IEnumerator LoadGame()
        {
            _ready = false;
            var paths = new List<string> { "UI/bg", "UI/gameBg" };
            var order = Mega10xEngine.DisplaySymbols;
            foreach (var s in order) paths.Add("Symbols/" + SymbolFiles[s]);
            var requests = paths.Select(p => Resources.LoadAsync<Sprite>(ResourceRoot + p)).ToArray();
            while (requests.Any(r => !r.isDone))
            {
                _loading.SetProgress(requests.Average(r => r.progress));
                yield return null;
            }

            var missing = new List<string>();
            for (int i = 0; i < requests.Length; i++)
                if (requests[i].asset == null) missing.Add(paths[i]);
            if (missing.Count > 0)
            {
                Debug.LogError("Mega 10X Pay: missing art in Resources/" + ResourceRoot + ": " + string.Join(", ", missing.ToArray()));
                _loading.ShowError("Failed to load the game. Please check your installation and try again.");
                yield break;
            }

            _bgSprite = (Sprite)requests[0].asset;
            _gameBgSprite = (Sprite)requests[1].asset;
            _symbols = new Dictionary<Sym, Sprite>();
            for (int i = 0; i < order.Length; i++) _symbols[order[i]] = (Sprite)requests[2 + i].asset;

            string buildError = null;
            try { BuildGameUI(); }
            catch (Exception e)
            {
                Debug.LogException(e);
                buildError = "Failed to load the game. Please try again.";
            }
            if (buildError != null)
            {
                _loading.ShowError(buildError);
                yield break;
            }

            // One rendered frame under the loading screen uploads every texture to the GPU, so the
            // first spin never stutters drawing them for the first time.
            yield return null;
            yield return new WaitForEndOfFrame();

            _ready = true;
            if (_loadingReels != null) _loadingReels.SetActive(false);
            RefreshControls();
            _loading.SetProgress(1);
            _loading.SetReady();
        }

        private void RetryLoad()
        {
            if (_loadRoutine != null) StopCoroutine(_loadRoutine);
            for (int i = _card.childCount - 1; i >= 0; i--) Destroy(_card.GetChild(i).gameObject);
            _loading.ClearError();
            _loadRoutine = StartCoroutine(LoadGame());
        }

        private void OnLoadingDone()
        {
            _loading = null;
            _sound.StartBackgroundMusic();
        }

        // ==========================================================================================
        // UI construction
        // ==========================================================================================

        private void BuildGameUI()
        {
            // Full-screen backdrop behind the game card — crops rather than stretches.
            var backdrop = Ui.Image("GameBg", _backdropRoot, _gameBgSprite, Color.white);
            var fitter = backdrop.gameObject.AddComponent<AspectRatioFitter>();
            fitter.aspectMode = AspectRatioFitter.AspectMode.EnvelopeParent;
            fitter.aspectRatio = _gameBgSprite.rect.width / _gameBgSprite.rect.height;

            _scene = SlotScene.Create(_card, _bgSprite, _symbols);

            BuildLogo();

            _loadingReels = Ui.Rect("LoadingReels", _card).Place(0, 0, SlotScene.CanvasWidth, SlotScene.CanvasHeight).gameObject;
            Ui.Image("Black", _loadingReels.transform, ProcSprites.White, Color.black).rectTransform.Stretch();
            Ui.Text("Label", _loadingReels.transform, "Loading reels...", 20, Ui.Hex(0xfcd34d, 0.7f), TextAnchor.MiddleCenter, FontStyle.Normal).rectTransform.Stretch();

            BuildRewardBadge();
            BuildErrorBox();
            BuildControlBar();

            _scene.UpdateReadouts(Bet, _winAmount);
            RefreshControls();
        }

        /// <summary>The game's name logo, top centre over the band above the reels, with a slow pulse
        /// and a light shine sweeping across its letters now and then.</summary>
        private void BuildLogo()
        {
            float w = LogoHeight * LogoAspect;
            _logo = Ui.Rect("Logo", _card).PlaceCentered(SlotScene.CanvasWidth / 2, LogoTop + LogoHeight / 2, w, LogoHeight);
            var img = Ui.Image("Art", _logo, _logoSprite, Color.white);
            img.rectTransform.Stretch();
            var mask = img.gameObject.AddComponent<Mask>();
            mask.showMaskGraphic = true;
            _shine = Ui.Image("Shine", img.transform, ProcSprites.ShineBand(), Color.white).rectTransform;
            _shine.anchorMin = _shine.anchorMax = new Vector2(0, 0.5f);
            _shine.pivot = new Vector2(0.5f, 0.5f);
            _shine.sizeDelta = new Vector2(w * 3, LogoHeight);
            _shine.anchoredPosition = new Vector2(-w * 2, 0);
        }

        private void BuildRewardBadge()
        {
            _rewardBadge = Ui.Rect("RewardFreeSpins", _card).Place(SlotScene.CanvasWidth - 16 - 230, 16, 230, 40).gameObject;
            Ui.Image("Back", _rewardBadge.transform, ProcSprites.RoundedBox(20, new Color(0, 0, 0, 0.7f), Ui.Hex(0xfcd34d), 2), Color.white).rectTransform.Stretch();
            _rewardText = Ui.Text("Label", _rewardBadge.transform, "", 18, Ui.Hex(0xfcd34d));
            _rewardText.rectTransform.Stretch();
            _rewardBadge.SetActive(false);
        }

        private void UpdateRewardBadge()
        {
            if (_rewardBadge == null) return;
            _rewardBadge.SetActive(_rewardSpins != null);
            if (_rewardSpins != null)
                _rewardText.text = "FREE SPINS " + (_rewardSpins.Total - _rewardSpins.Left) + " / " + _rewardSpins.Total;
        }

        private void BuildErrorBox()
        {
            var rt = Ui.Rect("Error", _card);
            rt.anchorMin = rt.anchorMax = new Vector2(0, 1);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(SlotScene.CanvasWidth / 2, -SlotScene.CanvasHeight / 2);
            Ui.Image("Back", rt, ProcSprites.RoundedBox(6, Ui.Hex(0x7f1d1d, 0.7f), Color.clear, 0), Color.white).rectTransform.Stretch();
            var layout = rt.gameObject.AddComponent<HorizontalLayoutGroup>();
            layout.padding = new RectOffset(32, 32, 16, 16);
            layout.childControlWidth = layout.childControlHeight = true;
            var fit = rt.gameObject.AddComponent<ContentSizeFitter>();
            fit.horizontalFit = fit.verticalFit = ContentSizeFitter.FitMode.PreferredSize;
            _errorText = Ui.Text("Message", rt, "", 24, Ui.Hex(0xfee2e2), TextAnchor.MiddleCenter, FontStyle.Normal);
            // the background is not a layout child
            rt.GetChild(0).gameObject.AddComponent<LayoutElement>().ignoreLayout = true;
            _errorRoot = rt.gameObject;
            _errorRoot.SetActive(false);
        }

        private void ShowError(string message)
        {
            if (_errorRoot == null) return;
            _errorRoot.SetActive(message != null);
            if (message != null) _errorText.text = message;
        }

        /// <summary>The bottom controller: [Menu][BET−][BET+] [BALANCE] [AUTO] [SPIN], spanning the reel
        /// frame's width in bg.webp (x = 131..902 of its 1024px).</summary>
        private void BuildControlBar()
        {
            var bar = Ui.Rect("ControlBar", _card).Place(ControllerLeft, SlotScene.CanvasHeight - ControllerHeight, ControllerWidth, ControllerHeight);
            Ui.Image("Back", bar, ProcSprites.GradientPanel(ControllerWidth, ControllerHeight, 12, Ui.Hex(0x171717), Ui.Hex(0x262626), Ui.Hex(0x0a0a0a), Color.clear, 0), Color.white, true)
              .rectTransform.Stretch();

            const float size = 52, pad = 16, gap = 10, spinW = 144, spinH = 64;
            float y = (ControllerHeight - size) / 2;
            Sprite chrome = ProcSprites.GradientPanel(size, size, 10, Ui.Hex(0xe5e5e5), Ui.Hex(0xa3a3a3), Ui.Hex(0x525252), Ui.Hex(0x0a0a0a), 1);
            Sprite amber = ProcSprites.GradientPanel(size, size, 10, Ui.Hex(0xfde68a), Ui.Hex(0xfbbf24), Ui.Hex(0xd97706), Ui.Hex(0x92400e), 1);
            Color ledge = Ui.Hex(0x0a0a0a), ledgeActive = Ui.Hex(0x78350f);
            Color ink = Ui.Hex(0x171717);

            Func<string, float, BevelButtonFactory.Bevel> square = (name, x) =>
                BevelButtonFactory.Create(name, bar, x, y, size, size, 10, chrome, amber, ledge, ledgeActive, 4, 7, 9, 0.38f, 0.6f);

            float cx = pad;
            _menuBtn = square("Menu", cx);
            for (int i = 0; i < 3; i++)
                Ui.Image("Bar" + i, _menuBtn.Content, ProcSprites.RoundedBox(1.5f, Color.white, Color.clear, 0), ink)
                  .rectTransform.PlaceCentered(size / 2, size / 2 + (i - 1) * 6.5f, 18, 3);
            _menuBtn.Button.OnClick = ToggleMenu;
            cx += size + gap;

            _betDownBtn = square("BetDown", cx);
            BetLabel(_betDownBtn, "−");
            _betDownBtn.Button.OnClick = () => ChangeBet(-1);
            cx += size + gap;

            _betUpBtn = square("BetUp", cx);
            BetLabel(_betUpBtn, "+");
            _betUpBtn.Button.OnClick = () => ChangeBet(1);
            cx += size + gap;

            float balanceW = ControllerWidth - pad * 2 - (size * 4 + spinW) - gap * 5;
            BuildBalancePill(bar, cx, (ControllerHeight - 56) / 2, balanceW, 56);
            cx += balanceW + gap;

            _autoBtn = square("Auto", cx);
            Ui.Image("Icon", _autoBtn.Content, ProcSprites.AutoplayIcon(), Color.white).rectTransform.PlaceCentered(size / 2, size / 2 - 5, 18, 18);
            Ui.Text("Label", _autoBtn.Content, "AUTO", 9, ink).rectTransform.PlaceCentered(size / 2, size / 2 + 12, size, 12);
            _autoBtn.Button.OnClick = () => { _autoplay = !_autoplay; RefreshControls(); };
            cx += size + gap;

            _spinBtn = BevelButtonFactory.Create("Spin", bar, cx, (ControllerHeight - spinH) / 2, spinW, spinH, 16,
                ProcSprites.GradientPanel(spinW, spinH, 16, Ui.Hex(0xbef264), Ui.Hex(0x22c55e), Ui.Hex(0x15803d), Ui.Hex(0x022c22), 2), null,
                Ui.Hex(0x052e16), Ui.Hex(0x052e16), 5, 9, 14, 0.28f, 0.5f);
            _spinBtn.Button.DisabledAlpha = 0.5f;
            _spinLabel = Ui.Text("Label", _spinBtn.Content, "SPIN", 24, Color.white);
            _spinLabel.rectTransform.PlaceCentered(spinW / 2, spinH / 2 - 6, spinW, 30);
            Ui.Text("Sub", _spinBtn.Content, "HOLD FOR AUTO SPIN", 9, new Color(1, 1, 1, 0.9f), TextAnchor.MiddleCenter, FontStyle.Normal)
              .rectTransform.PlaceCentered(spinW / 2, spinH / 2 + 16, spinW, 12);
            _spinBtn.Button.OnClick = RequestSpin;
        }

        private static void BetLabel(BevelButtonFactory.Bevel b, string sign)
        {
            var ink = Ui.Hex(0x171717);
            Ui.Text("Bet", b.Content, "BET", 11, ink).rectTransform.PlaceCentered(26, 19, 52, 14);
            Ui.Text("Sign", b.Content, sign, 22, ink).rectTransform.PlaceCentered(26, 35, 52, 22);
        }

        private void BuildBalancePill(RectTransform bar, float x, float y, float w, float h)
        {
            var pill = Ui.Rect("Balance", bar).Place(x, y, w, h);
            float glowPad = ProcSprites.SoftPad(8);
            _balanceGlow = Ui.Image("Glow", pill, ProcSprites.SoftRect(6, 8), Ui.Hex(0xfbbf24, 0.8f));
            _balanceGlow.rectTransform.Stretch(-glowPad, -glowPad, -glowPad, -glowPad);
            _balanceGlow.enabled = false;
            Ui.Image("Back", pill, ProcSprites.GradientPanel(w, h, 6, Ui.Hex(0x1e293b), Ui.Hex(0x0f172a), Color.black, Ui.Hex(0x78350f, 0.7f), 2), Color.white)
              .rectTransform.Stretch();

            var row = Ui.Rect("Row", pill).Stretch(20, 0, 20, 0);
            var hlg = row.gameObject.AddComponent<HorizontalLayoutGroup>();
            hlg.childAlignment = TextAnchor.MiddleCenter;
            hlg.spacing = 12;
            hlg.childControlWidth = hlg.childControlHeight = true;
            hlg.childForceExpandWidth = hlg.childForceExpandHeight = false;

            var label = Ui.Text("Label", row, "BALANCE", 12, Ui.Hex(0xfde68a, 0.8f));
            Ui.Layout(label, -1, 20);
            var coin = Ui.Image("Coin", row, ProcSprites.CoinIcon(), Color.white);
            Ui.Layout(coin, 20, 20);
            Ui.Text("$", coin.transform, "$", 11, Ui.Hex(0x92400e)).rectTransform.Stretch(0, 1, 0, 0);
            _balanceText = Ui.Text("Value", row, "", 24, Ui.Hex(0xfcd34d), TextAnchor.MiddleRight);
            Ui.Layout(_balanceText, -1, 30, -1, -1, 90);
            UpdateBalanceText();
        }

        // ==========================================================================================
        // Controls
        // ==========================================================================================

        private void RefreshControls()
        {
            if (_spinBtn == null) return;
            _menuBtn.SetActive(_menuOpen);
            _autoBtn.SetActive(_autoplay);
            _betDownBtn.Button.Interactable = _betIndex > 0 && !_spinning;
            _betUpBtn.Button.Interactable = _betIndex < _betLevels.Length - 1 && !_spinning;
            _spinBtn.Button.Interactable = _ready && !_spinning;
            _spinLabel.text = _spinning ? "..." : "SPIN";
        }

        public void ChangeBet(int direction)
        {
            if (_spinning) return;
            _betIndex = Mathf.Clamp(_betIndex + direction, 0, _betLevels.Length - 1);
            if (_scene != null) _scene.UpdateReadouts(Bet, _winAmount);
            RefreshControls();
        }

        public void ToggleMenu()
        {
            if (_menuOpen) CloseMenu();
            else
            {
                _menuOpen = true;
                // Just above the Menu key at the bar's left end.
                _menu = GameMenu.Create(_card, ControllerLeft + 8, 86, _sound, GoHome, OpenInfo, CloseMenu);
            }
            RefreshControls();
        }

        private void CloseMenu()
        {
            _menuOpen = false;
            if (_menu != null) Destroy(_menu.gameObject);
            _menu = null;
            RefreshControls();
        }

        /// <summary>Home: there is no lobby in this build, so it restarts the game.</summary>
        private void GoHome()
        {
            SceneManager.LoadScene(SceneManager.GetActiveScene().buildIndex);
        }

        public void OpenInfo()
        {
            if (_info != null || _symbols == null) return;
            // Read fresh on open so the popup always reflects the live RTP config.
            _info = InfoScreen.Create(_overlay, _symbols, _engine.GetRtpConfig(), Bet, () => _info = null);
        }

        public void SetAutoplay(bool on) { _autoplay = on; RefreshControls(); }

        /// <summary>Test hook: overrides the balance (e.g. to check "Insufficient balance").</summary>
        public void SetBalanceForTest(double balance) { _balance = _shownBalance = balance; _counting = false; UpdateBalanceText(); }

        // ==========================================================================================
        // Spinning
        // ==========================================================================================

        public void RequestSpin()
        {
            if (!_ready || _scene == null || _spinning || _spinLock) return;
            StartCoroutine(RunSpin());
        }

        private void SetBalance(double value)
        {
            _balance = value;
            if (value > _shownBalance)
            {
                // WIN shows at once; the balance counts up — bigger wins count a little longer.
                _countFrom = _shownBalance;
                _countTo = value;
                _countDuration = (float)Math.Min(2700, 750 + _winAmount * 90) / 1000f;
                _countStart = Time.unscaledTime;
                _counting = true;
            }
            else
            {
                _shownBalance = value;
                _counting = false;
            }
            UpdateBalanceText();
        }

        private IEnumerator RunSpin()
        {
            // A Player Reward free spin: no bet taken, played at the bet the reward was claimed at.
            bool rewardFree = _engine.RewardFreeSpinsState() != null;
            double stake = rewardFree ? 0 : Bet;
            if (_balance < stake)
            {
                ShowError("Insufficient balance");
                _autoplay = false;
                RefreshControls();
                yield break;
            }

            ShowError(null);
            _spinning = true;
            _winAmount = 0;
            _scene.UpdateReadouts(Bet, 0);
            RefreshControls();

            if (_winGlowActive)
            {
                float remaining = WinGlowMinDisplay - (Time.unscaledTime - _winGlowStart);
                if (remaining > 0) yield return new WaitForSecondsRealtime(remaining);
                _scene.SetWinGlow(false);
                _winGlowActive = false;
            }

            // The bet leaves the balance the moment the spin starts; a win is added once the reels land.
            _spinLock = true;
            double balanceBefore = _balance;
            SetBalance(Round2(balanceBefore - stake));

            SpinResult result = null;
            string failure = null;
            try
            {
                if (ForcedNextResult != null)
                {
                    result = ForcedNextResult;
                    result.Balance = Round2(balanceBefore - stake + result.WinAmount);
                    ForcedNextResult = null;
                }
                else
                {
                    result = _engine.Spin(Bet, balanceBefore);
                }
            }
            catch (Exception e)
            {
                Debug.LogException(e);
                failure = string.IsNullOrEmpty(e.Message) ? "Spin failed" : e.Message;
            }
            if (failure != null)
            {
                // The spin itself failed — give the bet back.
                SetBalance(balanceBefore);
                ShowError(failure);
                _autoplay = false;
                _spinLock = false;
                _spinning = false;
                RefreshControls();
                yield break;
            }

            LastResult = result;
            _rewardSpins = _engine.RewardFreeSpinsState();
            UpdateRewardBadge();

            try
            {
                _sound.StartReelSpinLoop();
                yield return _scene.Spin(result.Reels, result.HalfStopReels, i => _sound.PlayReelStop());
                _sound.StopReelSpinLoop();

                MultiplierStamp.Handle stamp = null;
                bool celebrate = false;
                if (result.WinAmount > 0)
                {
                    // Only the symbols that make the win glow (a cherry win doesn't light the BAR beside it).
                    _scene.SetWinGlow(true, result.WinningReels);
                    _winGlowActive = true;
                    _winGlowStart = Time.unscaledTime;
                    // 10X / 3X multiplied this win: slam the multiplier first, WIN updates as it lands.
                    if (result.WildMultiplier > 1)
                    {
                        stamp = _scene.PlayMultiplierStamp(result.WildMultiplier);
                        celebrate = true;
                        _celebrating = true;
                        while (!stamp.Landed) yield return null;
                    }
                    if (result.WinAmount >= Bet * CoinShowerMinX)
                    {
                        _scene.PlayCoinShower((float)(25 + result.WinAmount / Bet / 2));
                        celebrate = true;
                        _celebrating = true;
                    }
                }
                if (celebrate) StartCoroutine(WaitForCelebrations(++_celebrationId, stamp));

                _winAmount = result.WinAmount;
                SetBalance(result.Balance);
                _scene.UpdateReadouts(Bet, _winAmount);

                // Fire-and-forget: purely for the admin dashboard; gameplay never waits on it.
                SpinLogger.Log(this, ApiBaseUrl, stake, result);

                if (result.WinAmount > 0) _sound.PlayWinChime();
            }
            finally
            {
                _sound.StopReelSpinLoop();
                _spinLock = false;
                _spinning = false;
                RefreshControls();
            }
        }

        private IEnumerator WaitForCelebrations(int id, MultiplierStamp.Handle stamp)
        {
            while ((stamp != null && !stamp.Done) || (_scene != null && _scene.CoinShowerPlaying)) yield return null;
            if (id == _celebrationId) _celebrating = false;
        }

        // ==========================================================================================
        // Per frame
        // ==========================================================================================

        private void Update()
        {
            float now = Time.unscaledTime;

            // Balance count-up (ease-out cubic), with the pill glowing and its digits pulsing meanwhile.
            if (_counting)
            {
                float t = Mathf.Clamp01((now - _countStart) / _countDuration);
                double eased = 1 - Math.Pow(1 - t, 3);
                _shownBalance = t >= 1 ? _countTo : Round2(_countFrom + (_countTo - _countFrom) * eased);
                if (t >= 1) _counting = false;
                UpdateBalanceText();
            }
            if (_balanceGlow != null)
            {
                bool glowing = _shownBalance < _balance;
                if (_balanceGlow.enabled != glowing) _balanceGlow.enabled = glowing;
                float pop = glowing ? 1 + 0.08f * Mathf.Abs(Mathf.Sin(now * Mathf.PI * 2)) : 1;
                _balanceText.rectTransform.localScale = new Vector3(pop, pop, 1);
            }

            // Full frame rate while a spin or celebration is on screen; back to the idle cap after.
            int fps = (_spinning || _celebrating) ? FullRate() : IdleMaxFps;
            if (Application.targetFrameRate != fps) Application.targetFrameRate = fps;

            AnimateLogo(now);

            // A Player Reward's free spins play themselves, one after another.
            bool rewardGo = _rewardSpins != null && !_spinning && _ready;
            _rewardSince = rewardGo ? (_rewardSince < 0 ? now : _rewardSince) : -1;
            if (rewardGo && now - _rewardSince >= 0.9f) { _rewardSince = -1; RequestSpin(); }

            // Autoplay: wait a beat after each landing, then fire the next spin.
            bool autoGo = _autoplay && _rewardSpins == null && !_spinning && _ready && _info == null;
            _autoSince = autoGo ? (_autoSince < 0 ? now : _autoSince) : -1;
            if (autoGo && now - _autoSince >= 0.7f) { _autoSince = -1; RequestSpin(); }

            if (_menuOpen && _info == null && InfoScreen.EscapePressed()) CloseMenu();
        }

        private static int FullRate()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            return -1; // the browser's own frame timing; a fixed rate uses timers and stutters
#else
            double hz = Screen.currentResolution.refreshRateRatio.value;
            return hz > 1 ? Mathf.RoundToInt((float)hz) : 60;
#endif
        }

        private void UpdateBalanceText()
        {
            if (_balanceText == null) return;
            string s = _shownBalance.ToString("F2", CultureInfo.InvariantCulture);
            if (s == _shownBalanceText) return;
            _shownBalanceText = s;
            _balanceText.text = s;
        }

        private void AnimateLogo(float now)
        {
            if (_logo == null) return;
            // m10LogoPulse: 2.4s ease-in-out between 1 and 1.04
            float pulse = 0.5f - 0.5f * Mathf.Cos(now / 2.4f * Mathf.PI * 2);
            float s = 1 + 0.04f * pulse;
            _logo.localScale = new Vector3(s, s, 1);
            // m10LogoShine: idle for the first half of each 3.2s cycle, then sweeps across
            float w = LogoHeight * LogoAspect;
            float phase = (now % 3.2f) / 3.2f;
            float p = phase < 0.5f ? 0 : Mathf.SmoothStep(0, 1, (phase - 0.5f) / 0.5f);
            _shine.anchoredPosition = new Vector2(Mathf.Lerp(-1.5f * w, 2.5f * w, p), 0);
        }

        private void OnDestroy()
        {
            ProcSprites.Clear();
        }
    }
}
