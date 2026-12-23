[assembly: MelonInfo(typeof(PZLoadingScreen.Core), "PZLoadingScreen", "1.1.0", "EtherSystem", null)]
[assembly: MelonGame("Hinterland", "TheLongDark")]

namespace PZLoadingScreen
{
    public class Core : MelonMod
    {
        public override void OnInitializeMelon()
        {
            Log.Msg("Initialized.");
        }

        public override void OnSceneWasLoaded(int buildIndex, string sceneName)
        {
            if (string.IsNullOrEmpty(sceneName)) return;

            string lower = sceneName.ToLowerInvariant();
            if (lower.Contains("boot") || lower.Contains("menu"))
            {
                LoadingIntro.Abort();
                LoadingIntro.AllowNextSequence();
                Log.Msg($"Armed intro on scene load: {sceneName}");
            }
        }
    }

    internal static class Log
    {
        internal static void Msg(string message) => MelonLogger.Msg(message);

        internal static void Warning(string message) => MelonLogger.Warning(message);

        internal static void Error(string message) => MelonLogger.Error(message);
    }

    internal static class LoadingIntro
    {
        private enum Phase
        {
            Idle,
            Holding,
            Released,
            Closing
        }

        private static readonly string[] Lines =
        {
            "These are the end-times",
            "There was no hope of Survival",
            "This is how you fade into the Long Dark"
        };

        private const string PromptText = "Click to continue";

        private const float StartDelay = 0.10f;
        private const float LineFadeIn = 1.0f;
        private const float LineVisible = 1.5f;
        private const float LineFadeOut = 1.0f;
        private const float LineDuration = LineFadeIn + LineVisible + LineFadeOut;

        private const float PromptFadeIn = 0.35f;
        private const float PromptBlinkHalf = 0.8f;
        private const float PromptBlinkMinAlpha = 0.35f;
        private const float PromptInputDelay = 0.10f;

        private const float BackgroundFadeIn = 0.5f;
        private const float MaxAnimationStep = 0.10f;
        private const float SlowCloseWarning = 3.0f;

        private static readonly List<UILabel> _hiddenLabels = new();

        private static Phase _phase = Phase.Idle;
        private static bool _allowNextSequence;
        private static Panel_Loading? _panel;
        private static UILabel? _introLabel;
        private static UILabel? _promptLabel;

        private static float _introTime;
        private static float _promptTime;
        private static bool _loaded;

        private static float _textureFieldAlpha;
        private static float _textureAlpha;
        private static float _backdropAlpha;

        private static float _startedAt;
        private static float _loadedAt;
        private static float _releasedAt;
        private static float _longestFrame;
        private static bool _slowCloseLogged;

        internal static bool IsHolding => _phase == Phase.Holding && _panel != null;

        internal static bool IsHoldingPanel(Panel_Loading panel) => IsHolding && _panel == panel;

        internal static bool IsManagedPanel(Panel_Loading panel) => _phase != Phase.Idle && _panel != null && _panel == panel;

        internal static void AllowNextSequence()
        {
            _allowNextSequence = true;
        }

        internal static void OnPanelOpening()
        {
            if (_phase == Phase.Closing || (_phase != Phase.Idle && _panel == null)) Finish();
        }

        internal static void OnPanelOpened(Panel_Loading panel)
        {
            if (_phase != Phase.Idle) return;
            if (!_allowNextSequence) return;
            if (panel.m_LoadingMainMenu) return;

            _allowNextSequence = false;

            try
            {
                Begin(panel);
            }
            catch (Exception e)
            {
                Log.Error($"Intro could not start, using the vanilla loading screen. {e}");
                Abort();
            }
        }

        internal static void OnPanelClosing(Panel_Loading panel)
        {
            if (!IsManagedPanel(panel)) return;

            if (_phase == Phase.Released) Log.Msg($"Loading panel closed {Time.realtimeSinceStartup - _releasedAt:0.00}s after the click.");
            else if (_phase == Phase.Holding) ApplyReleaseFlags(panel);

            _phase = Phase.Closing;
            SetActive(_introLabel, false);
            SetActive(_promptLabel, false);
        }

        internal static void OnPanelDisabled(Panel_Loading panel)
        {
            if (!IsManagedPanel(panel)) return;

            Finish();
            panel.m_HoldScreenAfterLoad = false;
            panel.m_ContinueToGame = false;
        }

        internal static void Abort()
        {
            if (_phase == Phase.Holding && _panel != null) ApplyReleaseFlags(_panel);

            Finish();
        }

        internal static void BeforeNativeUpdate(Panel_Loading panel)
        {
            if (!IsManagedPanel(panel)) return;

            if (_phase == Phase.Holding) ApplyHoldFlags(panel);
            else if (_phase == Phase.Released) ApplyReleaseFlags(panel);
        }

        internal static void AfterNativeUpdate(Panel_Loading panel)
        {
            if (!IsManagedPanel(panel)) return;

            try
            {
                if (_phase == Phase.Holding) TickHolding(panel);
                else if (_phase == Phase.Released) TickReleased(panel);
            }
            catch (Exception e)
            {
                Log.Error($"Intro stopped, releasing the loading screen. {e}");
                Abort();
            }
        }

        private static void Begin(Panel_Loading panel)
        {
            UILabel? introSource = GetIntroSource(panel);
            UILabel? promptSource = panel.m_ContinueLabel;

            if (introSource == null || promptSource == null)
            {
                Log.Warning("Loading labels not found on Panel_Loading, using the vanilla loading screen.");
                return;
            }

            _panel = panel;
            _introLabel = CloneLabel(introSource, "PZLoadingScreenIntro", 10);
            _promptLabel = CloneLabel(promptSource, "PZLoadingScreenContinue", 10);

            _introTime = -StartDelay;
            _promptTime = 0f;
            _loaded = false;
            _textureFieldAlpha = 0f;
            _textureAlpha = 0f;
            _backdropAlpha = 0f;
            _startedAt = Time.realtimeSinceStartup;
            _longestFrame = 0f;
            _slowCloseLogged = false;

            HideNativeLabel(panel.m_SceneLabel);
            HideNativeLabel(panel.m_GameModeLabel);
            HideNativeLabel(panel.m_ContinueLabel);
            HideNativeLabel(panel.m_CustomLoadScreenLabel);
            HideNativeLabel(panel.m_Label_Hint);
            HideNativeLabel(panel.m_Label_HintTitle);

            _phase = Phase.Holding;
            ApplyHoldFlags(panel);

            Log.Msg("Intro sequence started.");
        }

        private static void TickHolding(Panel_Loading panel)
        {
            float frame = Time.unscaledDeltaTime;
            float step = Mathf.Min(frame, MaxAnimationStep);
            _longestFrame = Mathf.Max(_longestFrame, frame);

            KeepBackgroundVisible(panel, step);

            _introTime += step;
            DrawIntro();

            if (!_loaded)
            {
                panel.m_ContinueToGame = false;
                if (!panel.HasFinishedLoading()) return;

                _loaded = true;
                _loadedAt = Time.realtimeSinceStartup;
                Log.Msg($"Loading finished in {_loadedAt - _startedAt:0.0}s (longest frame {_longestFrame:0.00}s). Continue prompt visible.");
                return;
            }

            _promptTime += step;
            DrawPrompt();

            bool clicked = Input.GetMouseButtonDown(0) || Input.anyKeyDown || panel.m_ContinueToGame;

            if (clicked && _promptTime >= PromptInputDelay) Release(panel);
            else panel.m_ContinueToGame = false;
        }

        private static void TickReleased(Panel_Loading panel)
        {
            if (_slowCloseLogged) return;

            float elapsed = Time.realtimeSinceStartup - _releasedAt;
            if (elapsed < SlowCloseWarning) return;

            _slowCloseLogged = true;
            Log.Warning($"Loading panel still open {elapsed:0.0}s after the click. HasFinishedLoading={panel.HasFinishedLoading()}, HasFinishedHolding={panel.HasFinishedHolding()}, BackgroundAlpha={panel.m_BackgroundTextureAlpha:0.00}");
        }

        private static void Release(Panel_Loading panel)
        {
            _phase = Phase.Released;
            _releasedAt = Time.realtimeSinceStartup;

            ApplyReleaseFlags(panel);
            SetActive(_introLabel, false);
            SetActive(_promptLabel, false);

            Log.Msg($"Continue input accepted {_releasedAt - _loadedAt:0.0}s after the end of loading.");
        }

        private static void Finish()
        {
            foreach (UILabel label in _hiddenLabels)
            {
                if (label != null) label.enabled = true;
            }

            _hiddenLabels.Clear();

            DestroyLabel(_introLabel);
            DestroyLabel(_promptLabel);

            _introLabel = null;
            _promptLabel = null;
            _panel = null;
            _phase = Phase.Idle;
        }

        private static void ApplyHoldFlags(Panel_Loading panel)
        {
            panel.m_ShowQuoteAfterLoad = false;
            panel.m_HoldScreenAfterLoad = true;
            panel.m_HoldFadeAfterLoad = false;
            panel.m_ContinueToGame = false;
        }

        private static void ApplyReleaseFlags(Panel_Loading panel)
        {
            panel.m_ShowQuoteAfterLoad = false;
            panel.m_HoldScreenAfterLoad = false;
            panel.m_HoldFadeAfterLoad = false;
            panel.m_ContinueToGame = true;
            panel.ResetMinHoldTime();
        }

        private static void KeepBackgroundVisible(Panel_Loading panel, float step)
        {
            if (_loaded)
            {
                _textureFieldAlpha = Mathf.Clamp01(_textureFieldAlpha + step / BackgroundFadeIn);
                _textureAlpha = Mathf.Clamp01(_textureAlpha + step / BackgroundFadeIn);
            }

            _textureFieldAlpha = Mathf.Max(_textureFieldAlpha, panel.m_BackgroundTextureAlpha);
            panel.m_BackgroundTextureAlpha = _textureFieldAlpha;

            _textureAlpha = HoldHighestAlpha(panel.m_BackgroundTexture, _textureAlpha);
            _backdropAlpha = HoldHighestAlpha(panel.m_Background, _backdropAlpha);
        }

        private static float HoldHighestAlpha(UIWidget? widget, float highest)
        {
            if (widget == null) return highest;

            float current = widget.alpha;
            if (current >= highest) return current;

            widget.alpha = highest;
            return highest;
        }

        private static void DrawIntro()
        {
            if (_introLabel == null) return;

            if (_introTime < 0f)
            {
                _introLabel.alpha = 0f;
                return;
            }

            int last = Lines.Length - 1;
            int index = Mathf.Min((int)(_introTime / LineDuration), last);
            float time = _introTime - index * LineDuration;
            float alpha = Mathf.Clamp01(time / LineFadeIn);

            if (index < last) alpha = Mathf.Min(alpha, Mathf.Clamp01((LineDuration - time) / LineFadeOut));

            _introLabel.text = Lines[index];
            _introLabel.alpha = alpha;
        }

        private static void DrawPrompt()
        {
            if (_promptLabel == null) return;

            float blink = Mathf.PingPong((_promptTime - PromptFadeIn) / PromptBlinkHalf, 1f);

            _promptLabel.text = PromptText;
            _promptLabel.alpha = _promptTime < PromptFadeIn ? _promptTime / PromptFadeIn : Mathf.Lerp(1f, PromptBlinkMinAlpha, blink);
        }

        private static UILabel? GetIntroSource(Panel_Loading panel)
        {
            if (panel.m_CustomLoadScreenLabel != null) return panel.m_CustomLoadScreenLabel;
            if (panel.m_SceneLabel != null) return panel.m_SceneLabel;
            return panel.m_GameModeLabel;
        }

        private static UILabel CloneLabel(UILabel source, string name, int depthOffset)
        {
            GameObject clone = UnityEngine.Object.Instantiate(source.gameObject);
            clone.name = name;
            clone.transform.SetParent(source.transform.parent, false);
            clone.transform.localPosition = source.transform.localPosition;
            clone.transform.localRotation = source.transform.localRotation;
            clone.transform.localScale = source.transform.localScale;
            clone.SetActive(true);

            UILabel label = clone.GetComponent<UILabel>();
            label.enabled = true;
            label.depth = source.depth + depthOffset;
            label.text = string.Empty;
            label.alpha = 0f;
            return label;
        }

        private static void HideNativeLabel(UILabel? label)
        {
            if (label == null || !label.enabled) return;

            label.enabled = false;
            _hiddenLabels.Add(label);
        }

        private static void SetActive(UILabel? label, bool active)
        {
            if (label != null) label.gameObject.SetActive(active);
        }

        private static void DestroyLabel(UILabel? label)
        {
            if (label != null) UnityEngine.Object.Destroy(label.gameObject);
        }
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.Enable))]
    internal static class Patch_Panel_Loading_Enable
    {
        private static void Prefix(bool enable)
        {
            if (enable) LoadingIntro.OnPanelOpening();
        }

        private static void Postfix(Panel_Loading __instance, bool enable)
        {
            if (enable) LoadingIntro.OnPanelOpened(__instance);
            else LoadingIntro.OnPanelClosing(__instance);
        }
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.OnDisable))]
    internal static class Patch_Panel_Loading_OnDisable
    {
        private static void Postfix(Panel_Loading __instance) => LoadingIntro.OnPanelDisabled(__instance);
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.Update))]
    internal static class Patch_Panel_Loading_Update
    {
        private static void Prefix(Panel_Loading __instance) => LoadingIntro.BeforeNativeUpdate(__instance);

        private static void Postfix(Panel_Loading __instance) => LoadingIntro.AfterNativeUpdate(__instance);
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.HasFinishedHolding))]
    internal static class Patch_Panel_Loading_HasFinishedHolding
    {
        private static bool Prefix(Panel_Loading __instance, ref bool __result)
        {
            if (!LoadingIntro.IsHoldingPanel(__instance)) return true;

            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.OnQuoteFinished))]
    internal static class Patch_Panel_Loading_OnQuoteFinished
    {
        private static bool Prefix(Panel_Loading __instance) => !LoadingIntro.IsManagedPanel(__instance);
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.SetRandomQuoteActive))]
    internal static class Patch_Panel_Loading_SetRandomQuoteActive
    {
        private static bool Prefix(Panel_Loading __instance) => !LoadingIntro.IsManagedPanel(__instance);
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.SetLoadingScreenText))]
    internal static class Patch_Panel_Loading_SetLoadingScreenText
    {
        private static bool Prefix(Panel_Loading __instance) => !LoadingIntro.IsManagedPanel(__instance);
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.QueueHintLabel))]
    internal static class Patch_Panel_Loading_QueueHintLabel
    {
        private static bool Prefix(Panel_Loading __instance) => !LoadingIntro.IsManagedPanel(__instance);
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.ShowHintLabel))]
    internal static class Patch_Panel_Loading_ShowHintLabel
    {
        private static bool Prefix(Panel_Loading __instance) => !LoadingIntro.IsManagedPanel(__instance);
    }

    [HarmonyPatch(typeof(Panel_Loading), nameof(Panel_Loading.OnHintFinished))]
    internal static class Patch_Panel_Loading_OnHintFinished
    {
        private static bool Prefix(Panel_Loading __instance) => !LoadingIntro.IsManagedPanel(__instance);
    }

    [HarmonyPatch(typeof(InterfaceManager), nameof(InterfaceManager.ShouldImmediatelyExitOverlay))]
    internal static class Patch_InterfaceManager_ShouldImmediatelyExitOverlay
    {
        private static bool Prefix(ref bool __result)
        {
            if (!LoadingIntro.IsHolding) return true;

            __result = false;
            return false;
        }
    }

    [HarmonyPatch(typeof(InterfaceManager), nameof(InterfaceManager.ShouldImmediatelyExitOverlayDuringStruggle))]
    internal static class Patch_InterfaceManager_ShouldImmediatelyExitOverlayDuringStruggle
    {
        private static bool Prefix(ref bool __result)
        {
            if (!LoadingIntro.IsHolding) return true;

            __result = false;
            return false;
        }
    }
}
