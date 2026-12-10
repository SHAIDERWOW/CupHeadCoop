using System;
using System.Collections.Generic;
using System.Reflection;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.UI;

namespace CupheadCoop
{
    /// <summary>
    /// Native "CO-OP ONLINE" / "ONLINE CO-OP" menu item (below START) and authentic Cuphead
    /// vintage parchment card submenu (cloning OptionsGUI's card Image/Sprite and SlotSelectScreen's
    /// Text font) with charcoal/crimson styling, native BACK prompt, Steam partner name, and
    /// auto-sizing card height.
    /// </summary>
    public static class CoopMainMenuUi
    {
        private const int MaxDynamicOptionSlots = 8;

        // Authentic Cuphead OptionsGUI card ink colors (charcoal unselected, crimson selected)
        private static readonly Color CardInkUnselected = new Color(0.15f, 0.15f, 0.14f, 1f);
        private static readonly Color CardInkSelected = new Color(0.77f, 0.14f, 0.12f, 1f);
        private static readonly Color CardInkSubtle = new Color(0.28f, 0.25f, 0.21f, 0.92f);
        private static readonly Color CardInkConnected = new Color(0.11f, 0.45f, 0.18f, 1f);
        private static readonly Color CardInkFeedback = new Color(0.62f, 0.22f, 0.08f, 1f);
        private static readonly Color FallbackCardBg = new Color(0.91f, 0.85f, 0.72f, 0.98f);

        private static SlotSelectScreen _boundScreen;
        private static Text _coopItemText;
        private static GameObject _submenuRoot;
        private static RectTransform _cardRect;
        private static Text _statusText;
        private static Text _codeText;
        private static Text _footerText;
        private static readonly List<Text> _optionTexts = new List<Text>();

        private static bool _coopItemSelected;
        private static bool _submenuOpen;
        private static int _submenuSelection;
        private static float _feedbackUntilTime;
        private static string _feedbackText = string.Empty;
        private static float _nextFriendsRefreshTime;
        private static readonly List<SteamFriendLobbyInfo> _friendsHosting = new List<SteamFriendLobbyInfo>();
        private static readonly List<string> _currentOptionLabels = new List<string>();

        private static bool _savedBackPromptState;
        private static bool _savedBackGlyphState;
        private static bool _savedBackSpacerState;
        private static bool _hasSavedBackPrompts;

        private static FieldInfo _fiAvailableItems;
        private static FieldInfo _fiMainMenuSelection;
        private static FieldInfo _fiMainMenuItems;
        private static FieldInfo _fiMainMenuChild;
        private static FieldInfo _fiSelectedColor;
        private static FieldInfo _fiUnselectedColor;
        private static FieldInfo _fiOptions;
        private static FieldInfo _fiOptionsPrefab;
        private static FieldInfo _fiBackPrompt;
        private static FieldInfo _fiBackGlyph;
        private static FieldInfo _fiBackSpacer;
        private static MethodInfo _miGetButtonDown;
        private static MethodInfo _miSetState;
        private static Type _stateEnumType;
        private static object _slotSelectStateValue;
        private static bool _reflectionReady;

        public static bool IsSubmenuOpen { get { return _submenuOpen; } }
        public static bool IsCoopItemBound { get { return _coopItemText != null && _boundScreen != null; } }
        public static bool IsCoopItemSelected { get { return _coopItemSelected; } }
        public static int CachedFriendsHostingCount { get { return _friendsHosting.Count; } }

        private static void EnsureReflection()
        {
            if (_reflectionReady)
                return;
            _reflectionReady = true;

            Type t = typeof(SlotSelectScreen);
            BindingFlags flags = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance;
            _fiAvailableItems = t.GetField("_availableMainMenuItems", flags);
            _fiMainMenuSelection = t.GetField("_mainMenuSelection", flags);
            _fiMainMenuItems = t.GetField("mainMenuItems", flags);
            _fiMainMenuChild = t.GetField("mainMenuChild", flags);
            _fiSelectedColor = t.GetField("mainMenuSelectedColor", flags);
            _fiUnselectedColor = t.GetField("mainMenuUnselectedColor", flags);
            _fiOptions = t.GetField("options", flags);
            _fiOptionsPrefab = t.GetField("optionsPrefab", flags);
            _fiBackPrompt = t.GetField("backPrompt", flags);
            _fiBackGlyph = t.GetField("backGlyph", flags);
            _fiBackSpacer = t.GetField("backSpacer", flags);
            _miGetButtonDown = t.GetMethod("GetButtonDown", flags, null, new Type[] { typeof(CupheadButton) }, null);
            _stateEnumType = t.GetNestedType("State", BindingFlags.Public | BindingFlags.NonPublic);
            if (_stateEnumType != null)
            {
                _miSetState = t.GetMethod("SetState", flags, null, new Type[] { _stateEnumType }, null);
                try { _slotSelectStateValue = Enum.Parse(_stateEnumType, "SlotSelect"); } catch { }
            }
        }

        public static void ResetState()
        {
            RestoreBackPrompts();
            SetMainMenuChildVisible(true);
            if (_submenuRoot != null)
            {
                try { _submenuRoot.SetActive(false); } catch { }
            }
            _boundScreen = null;
            _coopItemText = null;
            _submenuRoot = null;
            _cardRect = null;
            _statusText = null;
            _codeText = null;
            _footerText = null;
            _optionTexts.Clear();
            _currentOptionLabels.Clear();
            _coopItemSelected = false;
            _submenuOpen = false;
            _submenuSelection = 0;
            _feedbackText = string.Empty;
            _feedbackUntilTime = 0f;
            _friendsHosting.Clear();
        }

        public static void CloseSubmenu()
        {
            if (!_submenuOpen)
                return;
            _submenuOpen = false;
            if (_submenuRoot != null)
            {
                try { _submenuRoot.SetActive(false); } catch { }
            }
            RestoreBackPrompts();
            SetMainMenuChildVisible(true);
        }

        private static void SetMainMenuChildVisible(bool visible)
        {
            if (_boundScreen == null || _fiMainMenuChild == null)
                return;
            try
            {
                RectTransform child = _fiMainMenuChild.GetValue(_boundScreen) as RectTransform;
                if (child != null && child.gameObject.activeSelf != visible)
                {
                    child.gameObject.SetActive(visible);
                }
            }
            catch { }
        }

        private static void ShowBackPrompts()
        {
            if (_boundScreen == null)
                return;
            try
            {
                RectTransform bp = _fiBackPrompt != null ? (_fiBackPrompt.GetValue(_boundScreen) as RectTransform) : null;
                RectTransform bg = _fiBackGlyph != null ? (_fiBackGlyph.GetValue(_boundScreen) as RectTransform) : null;
                RectTransform bs = _fiBackSpacer != null ? (_fiBackSpacer.GetValue(_boundScreen) as RectTransform) : null;
                if (!_hasSavedBackPrompts)
                {
                    _savedBackPromptState = bp != null && bp.gameObject.activeSelf;
                    _savedBackGlyphState = bg != null && bg.gameObject.activeSelf;
                    _savedBackSpacerState = bs != null && bs.gameObject.activeSelf;
                    _hasSavedBackPrompts = true;
                }
                if (bp != null) bp.gameObject.SetActive(true);
                if (bg != null) bg.gameObject.SetActive(true);
                if (bs != null) bs.gameObject.SetActive(true);
            }
            catch { }
        }

        private static void RestoreBackPrompts()
        {
            if (!_hasSavedBackPrompts || _boundScreen == null)
                return;
            _hasSavedBackPrompts = false;
            try
            {
                RectTransform bp = _fiBackPrompt != null ? (_fiBackPrompt.GetValue(_boundScreen) as RectTransform) : null;
                RectTransform bg = _fiBackGlyph != null ? (_fiBackGlyph.GetValue(_boundScreen) as RectTransform) : null;
                RectTransform bs = _fiBackSpacer != null ? (_fiBackSpacer.GetValue(_boundScreen) as RectTransform) : null;
                if (bp != null) bp.gameObject.SetActive(_savedBackPromptState);
                if (bg != null) bg.gameObject.SetActive(_savedBackGlyphState);
                if (bs != null) bs.gameObject.SetActive(_savedBackSpacerState);
            }
            catch { }
        }

        private static string GetMainMenuItemLabel()
        {
            bool connected = CoopModManager.Instance != null
                && CoopModManager.Instance.Transport != null
                && CoopModManager.Instance.Transport.IsConnected;
            return CoopLocalization.Get(connected ? "menu_item_on" : "menu_item");
        }

        private static void SyncFontsFromScreen(SlotSelectScreen screen)
        {
            if (screen == null || _fiMainMenuItems == null)
                return;
            try
            {
                Text[] items = _fiMainMenuItems.GetValue(screen) as Text[];
                if (items == null || items.Length == 0 || items[0] == null || items[0].font == null)
                    return;
                Font gameFont = items[0].font;
                if (_coopItemText != null && _coopItemText.font != gameFont) _coopItemText.font = gameFont;
                if (_statusText != null && _statusText.font != gameFont) _statusText.font = gameFont;
                if (_codeText != null && _codeText.font != gameFont) _codeText.font = gameFont;
                if (_footerText != null && _footerText.font != gameFont) _footerText.font = gameFont;
                for (int i = 0; i < _optionTexts.Count; i++)
                {
                    if (_optionTexts[i] != null && _optionTexts[i].font != gameFont)
                        _optionTexts[i].font = gameFont;
                }
            }
            catch { }
        }

        private static string GetConnectedPartnerDisplayName()
        {
            CoopNetworkTransport tr = CoopModManager.Instance != null ? CoopModManager.Instance.Transport : null;
            if (tr == null || !tr.IsConnected)
                return string.Empty;

            try
            {
                if (tr.UsingSteamP2P && tr.RemoteSteamId.IsValid() && CoopNetworkTransport.IsSteamInitialized())
                {
                    string name = Steamworks.SteamFriends.GetFriendPersonaName(tr.RemoteSteamId);
                    if (!string.IsNullOrEmpty(name))
                        return name.ToUpperInvariant();
                }
            }
            catch { }

            return tr.Role == CoopRole.Host ? "PLAYER 2" : "HOST";
        }

        private static Text CloneCupheadText(Text template, Transform parent, string objName)
        {
            GameObject cloneObj = UnityEngine.Object.Instantiate(template.gameObject, parent, false);
            cloneObj.name = objName;
            cloneObj.SetActive(true);

            // Strip Cuphead localization components so language refreshes never overwrite our label
            MonoBehaviour[] comps = cloneObj.GetComponents<MonoBehaviour>();
            for (int i = 0; i < comps.Length; i++)
            {
                MonoBehaviour mb = comps[i];
                if (mb == null || mb is Text)
                    continue;
                string cName = mb.GetType().Name;
                if (cName.IndexOf("Localiz", StringComparison.OrdinalIgnoreCase) >= 0)
                {
                    UnityEngine.Object.Destroy(mb);
                }
            }

            Text txt = cloneObj.GetComponent<Text>();
            if (txt != null)
            {
                txt.horizontalOverflow = HorizontalWrapMode.Overflow;
                txt.verticalOverflow = VerticalWrapMode.Overflow;
                txt.alignment = TextAnchor.MiddleCenter;
            }
            return txt;
        }

        /// <summary>
        /// Extracts the authentic vintage parchment card Image (Sprite + Material + Color)
        /// from Cuphead's OptionsGUI instance or prefab so our Co-op card matches Options 1:1.
        /// </summary>
        private static Image FindOptionsCardImageTemplate(SlotSelectScreen screen)
        {
            try
            {
                MonoBehaviour optSource = null;
                if (_fiOptions != null)
                    optSource = _fiOptions.GetValue(screen) as MonoBehaviour;
                if (optSource == null && _fiOptionsPrefab != null)
                    optSource = _fiOptionsPrefab.GetValue(screen) as MonoBehaviour;
                if (optSource == null)
                    return null;

                Image[] imgs = optSource.GetComponentsInChildren<Image>(true);
                Image best = null;
                int bestScore = -1;
                for (int i = 0; i < imgs.Length; i++)
                {
                    Image img = imgs[i];
                    if (img == null || img.sprite == null)
                        continue;

                    // Reject dark or translucent full-screen dimmers (like OptionsGUI's dark Background)
                    if (img.color.a < 0.85f)
                        continue;
                    if ((img.color.r + img.color.g + img.color.b) < 1.8f)
                        continue;

                    RectTransform rt = img.rectTransform;
                    float w = rt != null ? Mathf.Abs(rt.rect.width) : 0f;
                    float h = rt != null ? Mathf.Abs(rt.rect.height) : 0f;
                    if (w >= 1150f && h >= 650f)
                        continue;

                    string goName = img.gameObject.name ?? string.Empty;
                    string spName = img.sprite.name ?? string.Empty;
                    if (goName.IndexOf("dim", StringComparison.OrdinalIgnoreCase) >= 0
                        || goName.IndexOf("fade", StringComparison.OrdinalIgnoreCase) >= 0
                        || goName.IndexOf("black", StringComparison.OrdinalIgnoreCase) >= 0)
                        continue;

                    int score = 0;
                    if (spName.IndexOf("card", StringComparison.OrdinalIgnoreCase) >= 0
                        || goName.IndexOf("card", StringComparison.OrdinalIgnoreCase) >= 0)
                        score += 100;
                    if (spName.IndexOf("pause", StringComparison.OrdinalIgnoreCase) >= 0
                        || spName.IndexOf("options", StringComparison.OrdinalIgnoreCase) >= 0
                        || spName.IndexOf("paper", StringComparison.OrdinalIgnoreCase) >= 0)
                        score += 50;
                    if (w >= 250f && h >= 180f)
                        score += 20;

                    if (score > bestScore && score >= 50)
                    {
                        best = img;
                        bestScore = score;
                    }
                }
                return best;
            }
            catch
            {
                return null;
            }
        }

        public static void OnSlotSelectStart(SlotSelectScreen screen)
        {
            if (!CoopConfig.EnableMainMenuCoop || screen == null)
                return;

            EnsureReflection();
            _boundScreen = screen;
            _coopItemSelected = false;
            _submenuOpen = false;
            _submenuSelection = 0;
            _coopItemText = null;
            _submenuRoot = null;
            _cardRect = null;
            _optionTexts.Clear();

            Text[] items = _fiMainMenuItems != null ? (_fiMainMenuItems.GetValue(screen) as Text[]) : null;
            if (items == null || items.Length == 0)
                return;

            List<Text> activeItems = new List<Text>();
            for (int i = 0; i < items.Length; i++)
            {
                if (items[i] != null && items[i].gameObject.activeSelf)
                {
                    activeItems.Add(items[i]);
                }
            }

            Text template = activeItems.Count > 0 ? activeItems[0] : items[0];
            if (template == null)
                return;

            Transform parent = template.transform.parent;
            if (parent == null)
                return;

            Transform existing = parent.Find("CoopOnlineMenuItem");
            if (existing != null)
            {
                UnityEngine.Object.Destroy(existing.gameObject);
            }

            Text txt = CloneCupheadText(template, parent, "CoopOnlineMenuItem");
            if (txt == null)
                return;

            txt.text = GetMainMenuItemLabel();
            Color unselColor = _fiUnselectedColor != null ? (Color)_fiUnselectedColor.GetValue(screen) : Color.white;
            txt.color = unselColor;

            // Place CO-OP ONLINE directly below START (index 1: START -> CO-OP ONLINE -> OPTIONS -> DLC -> EXIT)
            VerticalLayoutGroup vlg = parent.GetComponent<VerticalLayoutGroup>();
            if (vlg != null)
            {
                txt.transform.SetSiblingIndex(template.transform.GetSiblingIndex() + 1);
            }
            else if (activeItems.Count >= 2)
            {
                RectTransform firstRt = activeItems[0].GetComponent<RectTransform>();
                RectTransform secondRt = activeItems[1].GetComponent<RectTransform>();
                RectTransform cloneRt = txt.GetComponent<RectTransform>();
                if (firstRt != null && secondRt != null && cloneRt != null)
                {
                    float stepY = Mathf.Abs(firstRt.anchoredPosition.y - secondRt.anchoredPosition.y);
                    if (stepY < 20f || stepY > 140f)
                        stepY = 50f;
                    cloneRt.anchoredPosition = new Vector2(firstRt.anchoredPosition.x, firstRt.anchoredPosition.y - stepY);
                    for (int i = 1; i < activeItems.Count; i++)
                    {
                        RectTransform rt = activeItems[i].GetComponent<RectTransform>();
                        if (rt != null)
                        {
                            rt.anchoredPosition = new Vector2(rt.anchoredPosition.x, rt.anchoredPosition.y - stepY);
                        }
                    }
                }
            }

            _coopItemText = txt;
            BuildVintageCardSubmenu(screen, template);
            CupheadCoopBootstrapper.LogDebug("[CoopDiag] Injected CO-OP ONLINE below Start + OptionsGUI vintage card submenu.");
        }

        private static void BuildVintageCardSubmenu(SlotSelectScreen screen, Text template)
        {
            RectTransform menuChild = _fiMainMenuChild != null ? (_fiMainMenuChild.GetValue(screen) as RectTransform) : null;
            Transform canvasParent = menuChild != null ? menuChild.parent : template.transform.parent;
            if (canvasParent == null)
                return;

            Transform oldSub = canvasParent.Find("CoopOnlineSubmenuRoot");
            if (oldSub != null)
            {
                UnityEngine.Object.Destroy(oldSub.gameObject);
            }

            GameObject rootObj = new GameObject("CoopOnlineSubmenuRoot", typeof(RectTransform));
            rootObj.transform.SetParent(canvasParent, false);
            RectTransform rootRt = rootObj.GetComponent<RectTransform>();
            rootRt.anchorMin = Vector2.zero;
            rootRt.anchorMax = Vector2.one;
            rootRt.offsetMin = Vector2.zero;
            rootRt.offsetMax = Vector2.zero;

            // Create the vintage parchment card centered on screen (100% opaque cream card + vintage ink border)
            GameObject cardObj = new GameObject("CoopVintageCard", typeof(RectTransform), typeof(Image));
            cardObj.transform.SetParent(rootObj.transform, false);
            _cardRect = cardObj.GetComponent<RectTransform>();
            SetupCenteredRect(_cardRect, 0f, 10f, 540f, 330f);

            Image cardImg = cardObj.GetComponent<Image>();
            Image optTemplateImg = FindOptionsCardImageTemplate(screen);
            if (optTemplateImg != null && optTemplateImg.sprite != null)
            {
                cardImg.sprite = optTemplateImg.sprite;
                cardImg.type = optTemplateImg.type;
                cardImg.color = Color.white;
                if (optTemplateImg.material != null)
                    cardImg.material = optTemplateImg.material;
            }
            else
            {
                cardImg.color = FallbackCardBg;
                Outline outerBorder = cardObj.AddComponent<Outline>();
                outerBorder.effectColor = CardInkUnselected;
                outerBorder.effectDistance = new Vector2(3f, -3f);

                // Inner thin vintage frame line matching Cuphead's 1930s Options/Pause cards
                GameObject innerFrame = new GameObject("CoopCardInnerFrame", typeof(RectTransform), typeof(Image));
                innerFrame.transform.SetParent(cardObj.transform, false);
                RectTransform inRt = innerFrame.GetComponent<RectTransform>();
                inRt.anchorMin = Vector2.zero;
                inRt.anchorMax = Vector2.one;
                inRt.offsetMin = new Vector2(9f, 9f);
                inRt.offsetMax = new Vector2(-9f, -9f);
                Image inImg = innerFrame.GetComponent<Image>();
                inImg.color = FallbackCardBg;
                inImg.raycastTarget = false;
                Outline innerBorder = innerFrame.AddComponent<Outline>();
                innerBorder.effectColor = new Color(0.15f, 0.15f, 0.14f, 0.72f);
                innerBorder.effectDistance = new Vector2(1.5f, -1.5f);
            }

            int baseFontSize = template.fontSize > 0 ? template.fontSize : 32;
            int cardItemFont = Mathf.Max(22, Mathf.RoundToInt(baseFontSize * 0.84f));

            // Optional compact status line at top of card (only shown when in-session, offline, or feedback)
            _statusText = CloneCupheadText(template, cardObj.transform, "CoopCardStatus");
            SetupCenteredRect(_statusText.rectTransform, 0f, 84f, 500f, 28f);
            _statusText.fontSize = Mathf.Max(14, Mathf.RoundToInt(cardItemFont * 0.54f));
            _statusText.color = CardInkSubtle;

            // Optional lobby code line (only shown when hosting a Steam lobby)
            _codeText = CloneCupheadText(template, cardObj.transform, "CoopCardCode");
            SetupCenteredRect(_codeText.rectTransform, 0f, 60f, 500f, 24f);
            _codeText.fontSize = Mathf.Max(13, Mathf.RoundToInt(cardItemFont * 0.46f));
            _codeText.color = CardInkSubtle;

            // Pool of native Cuphead Text options inside the vintage card
            _optionTexts.Clear();
            for (int i = 0; i < MaxDynamicOptionSlots; i++)
            {
                Text opt = CloneCupheadText(template, cardObj.transform, "CoopCardOpt_" + i);
                SetupCenteredRect(opt.rectTransform, 0f, 24f - (i * 38f), 490f, 36f);
                opt.fontSize = cardItemFont;
                opt.color = CardInkUnselected;
                opt.raycastTarget = true;

                int capturedIndex = i;
                Button btn = opt.gameObject.GetComponent<Button>();
                if (btn == null)
                    btn = opt.gameObject.AddComponent<Button>();
                btn.transition = Selectable.Transition.None;
                btn.onClick.RemoveAllListeners();
                btn.onClick.AddListener(delegate
                {
                    if (_submenuOpen && capturedIndex < _currentOptionLabels.Count)
                    {
                        _submenuSelection = capturedIndex;
                        ExecuteSubmenuOption(capturedIndex);
                    }
                });

                opt.gameObject.SetActive(false);
                _optionTexts.Add(opt);
            }

            // Very subtle bottom-left footer on pure black background (F9 hint + unobtrusive v2.0.0)
            _footerText = CloneCupheadText(template, rootObj.transform, "CoopSubmenuFooter");
            RectTransform footRt = _footerText.rectTransform;
            footRt.anchorMin = new Vector2(0f, 0f);
            footRt.anchorMax = new Vector2(0f, 0f);
            footRt.pivot = new Vector2(0f, 0f);
            footRt.anchoredPosition = new Vector2(24f, 16f);
            footRt.sizeDelta = new Vector2(600f, 28f);
            _footerText.alignment = TextAnchor.LowerLeft;
            _footerText.fontSize = Mathf.Max(12, Mathf.RoundToInt(baseFontSize * 0.40f));
            _footerText.color = new Color(0.80f, 0.80f, 0.80f, 0.42f);

            rootObj.SetActive(false);
            _submenuRoot = rootObj;
        }

        private static void SetupCenteredRect(RectTransform rt, float x, float y, float w, float h)
        {
            if (rt == null)
                return;
            rt.anchorMin = new Vector2(0.5f, 0.5f);
            rt.anchorMax = new Vector2(0.5f, 0.5f);
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = new Vector2(x, y);
            rt.sizeDelta = new Vector2(w, h);
        }

        private static bool ScreenGetButtonDown(SlotSelectScreen screen, CupheadButton btn)
        {
            if (screen == null || _miGetButtonDown == null)
                return false;
            try
            {
                return (bool)_miGetButtonDown.Invoke(screen, new object[] { btn });
            }
            catch
            {
                return false;
            }
        }

        private static void PlayMenuSfx(string clip)
        {
            try
            {
                AudioManager.Play(clip);
            }
            catch { }
        }

        private static void ApplyMainMenuColors(SlotSelectScreen screen, bool coopHighlighted, int origSelection)
        {
            Text[] items = _fiMainMenuItems != null ? (_fiMainMenuItems.GetValue(screen) as Text[]) : null;
            Array avail = _fiAvailableItems != null ? (_fiAvailableItems.GetValue(screen) as Array) : null;
            Color selColor = _fiSelectedColor != null ? (Color)_fiSelectedColor.GetValue(screen) : Color.white;
            Color unselColor = _fiUnselectedColor != null ? (Color)_fiUnselectedColor.GetValue(screen) : Color.gray;

            if (items != null)
            {
                int activeOrigIdx = -1;
                if (!coopHighlighted && avail != null && origSelection >= 0 && origSelection < avail.Length)
                {
                    activeOrigIdx = Convert.ToInt32(avail.GetValue(origSelection));
                }

                for (int i = 0; i < items.Length; i++)
                {
                    if (items[i] != null)
                    {
                        items[i].color = (!coopHighlighted && i == activeOrigIdx) ? selColor : unselColor;
                    }
                }
            }

            if (_coopItemText != null)
            {
                _coopItemText.color = coopHighlighted ? selColor : unselColor;
            }
        }

        public static bool OnSlotSelectUpdateMainMenu(SlotSelectScreen screen)
        {
            if (!CoopConfig.EnableMainMenuCoop || screen == null)
                return true;

            EnsureReflection();

            if (_boundScreen != screen || _coopItemText == null)
            {
                OnSlotSelectStart(screen);
                if (_coopItemText == null)
                    return true;
            }

            SyncFontsFromScreen(screen);
            string desiredLabel = GetMainMenuItemLabel();
            if (_coopItemText.text != desiredLabel)
                _coopItemText.text = desiredLabel;

            // If F9 technical overlay is open, pause SlotSelectScreen input so nothing triggers behind it
            if (CoopModManager.Instance != null && CoopModManager.Instance.IsOverlayVisible)
                return false;

            Array avail = _fiAvailableItems != null ? (_fiAvailableItems.GetValue(screen) as Array) : null;
            int availLen = avail != null ? avail.Length : 0;
            if (availLen <= 0 || _fiMainMenuSelection == null)
                return true;

            int curSel = (int)_fiMainMenuSelection.GetValue(screen);

            // CASE 1: Vintage card Co-op submenu is OPEN
            if (_submenuOpen)
            {
                RefreshSubmenuVisuals();
                HandleSubmenuInput(screen);
                return false;
            }

            // CASE 2: User is hovering CO-OP ONLINE (located right below START, between index 0 and index 1)
            if (_coopItemSelected)
            {
                ApplyMainMenuColors(screen, true, curSel);

                if (ScreenGetButtonDown(screen, CupheadButton.MenuUp) || Input.GetKeyDown(KeyCode.UpArrow))
                {
                    _coopItemSelected = false;
                    _fiMainMenuSelection.SetValue(screen, 0);
                    ApplyMainMenuColors(screen, false, 0);
                    PlayMenuSfx("level_menu_move");
                }
                else if (ScreenGetButtonDown(screen, CupheadButton.MenuDown) || Input.GetKeyDown(KeyCode.DownArrow))
                {
                    _coopItemSelected = false;
                    int nextIdx = availLen > 1 ? 1 : 0;
                    _fiMainMenuSelection.SetValue(screen, nextIdx);
                    ApplyMainMenuColors(screen, false, nextIdx);
                    PlayMenuSfx("level_menu_move");
                }
                else if (ScreenGetButtonDown(screen, CupheadButton.Accept) || Input.GetKeyDown(KeyCode.Return))
                {
                    OpenSubmenu();
                    PlayMenuSfx("level_menu_select");
                }
                return false;
            }

            // CASE 3: User is on a normal Cuphead item -> smoothly enter CO-OP ONLINE between START (0) and index 1
            Color unselColor = _fiUnselectedColor != null ? (Color)_fiUnselectedColor.GetValue(screen) : Color.gray;
            if (_coopItemText != null)
                _coopItemText.color = unselColor;

            if (curSel == 0 && (ScreenGetButtonDown(screen, CupheadButton.MenuDown) || Input.GetKeyDown(KeyCode.DownArrow)))
            {
                _coopItemSelected = true;
                ApplyMainMenuColors(screen, true, curSel);
                PlayMenuSfx("level_menu_move");
                return false;
            }
            if (availLen > 1 && curSel == 1 && (ScreenGetButtonDown(screen, CupheadButton.MenuUp) || Input.GetKeyDown(KeyCode.UpArrow)))
            {
                _coopItemSelected = true;
                ApplyMainMenuColors(screen, true, curSel);
                PlayMenuSfx("level_menu_move");
                return false;
            }

            return true;
        }

        private static void OpenSubmenu()
        {
            _submenuOpen = true;
            _submenuSelection = 0;
            SetMainMenuChildVisible(false);
            ShowBackPrompts();
            if (_submenuRoot != null)
            {
                _submenuRoot.SetActive(true);
            }
            RefreshFriendsHostingNow(true);
            RefreshSubmenuVisuals();
        }

        public static void RefreshFriendsHostingNow(bool force)
        {
            if (!force && Time.unscaledTime < _nextFriendsRefreshTime)
                return;
            _nextFriendsRefreshTime = Time.unscaledTime + 3.0f;

            _friendsHosting.Clear();
            if (CoopModManager.Instance != null && CoopModManager.Instance.Transport != null)
            {
                CoopModManager.Instance.Transport.GetFriendsHostingCupheadLobbies(_friendsHosting);
            }
        }

        private static void RebuildOptionLabels()
        {
            _currentOptionLabels.Clear();
            bool inSession = CoopModManager.Instance != null
                && CoopModManager.Instance.Transport != null
                && CoopModManager.Instance.Transport.Role != CoopRole.None;

            if (!inSession)
            {
                _currentOptionLabels.Add(CoopLocalization.Get("host_steam"));
                _currentOptionLabels.Add(CoopLocalization.Get("join_code"));
                _currentOptionLabels.Add(CoopLocalization.Format("friends_hosting", _friendsHosting.Count));

                int maxFriends = MaxDynamicOptionSlots - 4;
                for (int i = 0; i < _friendsHosting.Count && i < maxFriends; i++)
                {
                    string name = (_friendsHosting[i].FriendName ?? "STEAM").ToUpperInvariant();
                    _currentOptionLabels.Add(CoopLocalization.Format("join_friend", name));
                }

                _currentOptionLabels.Add(CoopLocalization.Get("back"));
            }
            else
            {
                _currentOptionLabels.Add(CoopLocalization.Get("select_save"));
                _currentOptionLabels.Add(CoopLocalization.Get("invite_steam"));
                _currentOptionLabels.Add(CoopLocalization.Get("copy_code"));
                _currentOptionLabels.Add(CoopLocalization.Get("disconnect"));
                _currentOptionLabels.Add(CoopLocalization.Get("back"));
            }
        }

        private static void RefreshSubmenuVisuals()
        {
            if (_submenuRoot == null)
                return;

            CoopNetworkTransport tr = CoopModManager.Instance != null ? CoopModManager.Instance.Transport : null;
            RebuildOptionLabels();
            if (_submenuSelection >= _currentOptionLabels.Count)
                _submenuSelection = Math.Max(0, _currentOptionLabels.Count - 1);

            string statusLine = string.Empty;
            Color statusColor = CardInkSubtle;
            if (Time.unscaledTime < _feedbackUntilTime && !string.IsNullOrEmpty(_feedbackText))
            {
                statusLine = _feedbackText;
                statusColor = CardInkFeedback;
            }
            else if (tr != null && tr.Role != CoopRole.None)
            {
                if (tr.IsConnected)
                {
                    string partnerName = GetConnectedPartnerDisplayName();
                    statusLine = CoopLocalization.Format("connected_partner", partnerName, tr.LastRttMs);
                    statusColor = CardInkConnected;
                }
                else
                {
                    statusLine = CoopLocalization.Get("waiting_partner");
                    statusColor = CardInkSubtle;
                }
            }
            else if (!CoopNetworkTransport.IsSteamInitialized())
            {
                statusLine = CoopLocalization.Format("steam_offline", CoopConfig.OverlayKeyName.ToUpperInvariant());
                statusColor = CardInkFeedback;
            }

            bool showStatus = !string.IsNullOrEmpty(statusLine);
            bool showCode = tr != null && tr.Role != CoopRole.None && tr.UsingSteamP2P && tr.CurrentLobbyId.IsValid();

            // Auto-size vintage card height with generous bottom margin above "© 1930, MDHR, INC., Pause"
            int optCount = _currentOptionLabels.Count;
            float rowSpacing = 36f;
            float topPad = 42f;
            float headerBlockH = (showStatus ? 24f : 0f) + (showCode ? 20f : 0f) + ((showStatus || showCode) ? 14f : 0f);
            float cardH = Mathf.Max(310f, topPad + headerBlockH + (optCount * rowSpacing) + 84f);
            if (_cardRect != null)
            {
                SetupCenteredRect(_cardRect, 0f, 10f, 540f, cardH);
            }

            float cursorY = (cardH * 0.5f) - topPad;
            if (!showStatus && !showCode)
            {
                // Center options vertically inside the card (matching Cuphead's OptionsGUI 1:1)
                cursorY = ((optCount - 1) * rowSpacing * 0.5f) + 18f;
            }

            if (_statusText != null)
            {
                _statusText.text = statusLine;
                _statusText.color = statusColor;
                _statusText.gameObject.SetActive(showStatus);
                if (showStatus)
                {
                    SetupCenteredRect(_statusText.rectTransform, 0f, cursorY, 500f, 24f);
                    cursorY -= 22f;
                }
            }

            if (_codeText != null)
            {
                _codeText.gameObject.SetActive(showCode);
                if (showCode)
                {
                    _codeText.text = CoopLocalization.Format("code_prefix", tr.CurrentLobbyId.m_SteamID);
                    _codeText.color = CardInkSubtle;
                    SetupCenteredRect(_codeText.rectTransform, 0f, cursorY, 500f, 20f);
                    cursorY -= 20f;
                }
            }

            if (showStatus || showCode)
            {
                cursorY -= 16f;
            }

            for (int i = 0; i < _optionTexts.Count; i++)
            {
                Text opt = _optionTexts[i];
                if (opt == null)
                    continue;
                if (i < optCount)
                {
                    opt.gameObject.SetActive(true);
                    opt.text = _currentOptionLabels[i];
                    opt.color = (i == _submenuSelection) ? CardInkSelected : CardInkUnselected;
                    SetupCenteredRect(opt.rectTransform, 0f, cursorY - (i * rowSpacing), 490f, 34f);
                }
                else
                {
                    opt.gameObject.SetActive(false);
                }
            }

            if (_footerText != null)
            {
                string keyName = CoopConfig.OverlayKeyName.ToUpperInvariant();
                _footerText.text = CoopLocalization.Format("footer_hint", keyName, CoopProtocol.ModVersion);
            }
        }

        private static void HandleSubmenuInput(SlotSelectScreen screen)
        {
            RefreshFriendsHostingNow(false);
            int count = _currentOptionLabels.Count;
            if (count <= 0)
                return;
            if (_submenuSelection >= count)
                _submenuSelection = count - 1;

            if (ScreenGetButtonDown(screen, CupheadButton.Cancel) || Input.GetKeyDown(KeyCode.Escape))
            {
                CloseSubmenu();
                PlayMenuSfx("level_menu_select");
                return;
            }

            if (ScreenGetButtonDown(screen, CupheadButton.MenuUp) || Input.GetKeyDown(KeyCode.UpArrow))
            {
                _submenuSelection = (_submenuSelection - 1 + count) % count;
                PlayMenuSfx("level_menu_move");
                RefreshSubmenuVisuals();
            }
            else if (ScreenGetButtonDown(screen, CupheadButton.MenuDown) || Input.GetKeyDown(KeyCode.DownArrow))
            {
                _submenuSelection = (_submenuSelection + 1) % count;
                PlayMenuSfx("level_menu_move");
                RefreshSubmenuVisuals();
            }
            else if (ScreenGetButtonDown(screen, CupheadButton.Accept) || Input.GetKeyDown(KeyCode.Return))
            {
                ExecuteSubmenuOption(_submenuSelection);
            }
        }

        private static void SetFeedback(string msg)
        {
            _feedbackText = (msg ?? string.Empty).ToUpperInvariant();
            _feedbackUntilTime = Time.unscaledTime + 3.0f;
        }

        private static void JumpToSlotSelect()
        {
            CloseSubmenu();
            _coopItemSelected = false;
            if (_boundScreen != null && _miSetState != null && _slotSelectStateValue != null)
            {
                try
                {
                    if (_fiMainMenuSelection != null)
                        _fiMainMenuSelection.SetValue(_boundScreen, 0);
                    _miSetState.Invoke(_boundScreen, new object[] { _slotSelectStateValue });
                }
                catch (Exception ex)
                {
                    CupheadCoopBootstrapper.Log("[CoopDiag] JumpToSlotSelect error: " + ex.Message);
                }
            }
        }

        private static void ExecuteSubmenuOption(int idx)
        {
            if (CoopModManager.Instance == null || CoopModManager.Instance.Transport == null)
                return;

            CoopNetworkTransport tr = CoopModManager.Instance.Transport;
            PlayMenuSfx("level_menu_select");

            if (tr.Role == CoopRole.None)
            {
                if (idx == 0)
                {
                    tr.HostSteamLobby();
                    SetFeedback(CoopLocalization.Get("fb_creating"));
                    _submenuSelection = 0;
                    return;
                }
                if (idx == 1)
                {
                    string clip = (GUIUtility.systemCopyBuffer ?? string.Empty).Trim();
                    ulong lobbyId;
                    if (ulong.TryParse(clip, out lobbyId) && lobbyId != 0)
                    {
                        tr.JoinSteamLobby(lobbyId);
                        SetFeedback(CoopLocalization.Get("fb_joining"));
                    }
                    else
                    {
                        SetFeedback(CoopLocalization.Get("fb_copy_first"));
                    }
                    return;
                }
                if (idx == 2)
                {
                    RefreshFriendsHostingNow(true);
                    SetFeedback(CoopLocalization.Format("friends_hosting", _friendsHosting.Count));
                    return;
                }

                int friendOffset = idx - 3;
                int maxFriends = MaxDynamicOptionSlots - 4;
                int visibleFriends = Math.Min(_friendsHosting.Count, maxFriends);
                if (friendOffset >= 0 && friendOffset < visibleFriends)
                {
                    SteamFriendLobbyInfo info = _friendsHosting[friendOffset];
                    tr.JoinSteamLobby(info.LobbyId);
                    SetFeedback(CoopLocalization.Format("join_friend", info.FriendName));
                    return;
                }

                CloseSubmenu();
                return;
            }

            // In-session actions:
            // 0: SELECT SAVE, 1: INVITE ON STEAM, 2: COPY CODE, 3: DISCONNECT, 4: BACK
            if (idx == 0)
            {
                JumpToSlotSelect();
                return;
            }
            if (idx == 1)
            {
                if (tr.UsingSteamP2P && tr.CurrentLobbyId.IsValid())
                {
                    tr.InviteSteamFriend();
                    SetFeedback(CoopLocalization.Get("fb_invite_opened"));
                }
                else
                {
                    SetFeedback(CoopLocalization.Get("fb_waiting_lobby"));
                }
                return;
            }
            if (idx == 2)
            {
                if (tr.UsingSteamP2P && tr.CurrentLobbyId.IsValid())
                {
                    GUIUtility.systemCopyBuffer = tr.CurrentLobbyId.m_SteamID.ToString();
                    SetFeedback(CoopLocalization.Get("fb_code_copied"));
                }
                else
                {
                    SetFeedback(CoopLocalization.Get("fb_no_code"));
                }
                return;
            }
            if (idx == 3)
            {
                tr.Disconnect();
                SetFeedback(CoopLocalization.Get("fb_disconnected"));
                _submenuSelection = 0;
                return;
            }

            CloseSubmenu();
        }

        public static void DrawSubmenuGui()
        {
        }
    }
}
