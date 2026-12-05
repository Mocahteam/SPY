using FYFY;
using Newtonsoft.Json.Linq;
using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;
using System.Runtime.InteropServices;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

/// <summary>
/// This system manage the settings window
/// </summary>
public class SettingsManager : FSystem
{
	private readonly Family f_localizationLoaded = FamilyManager.getFamily(new AllOfComponents(typeof(LocalizationLoaded)));
	private readonly Family f_settingsOpened = FamilyManager.getFamily(new AllOfComponents(typeof(SettingsManagerBridge)), new AnyOfProperties(PropertyMatcher.PROPERTY.ACTIVE_IN_HIERARCHY));
	private readonly Family f_allTexts = FamilyManager.getFamily(new AllOfComponents(typeof(TextMeshProUGUI)));
	private readonly Family f_textsSelectable = FamilyManager.getFamily(new AllOfComponents(typeof(TextMeshProUGUI), typeof(Selectable)));
	private readonly Family f_modifiableFonts = FamilyManager.getFamily(new AnyOfComponents(typeof(TextMeshProUGUI), typeof(TMP_InputField)), new NoneOfTags("UI_OverrideFont"));
	private readonly Family f_fixedFonts = FamilyManager.getFamily(new AllOfComponents(typeof(TextMeshProUGUI)), new AnyOfTags("UI_OverrideFont"));
	private readonly Family f_dropdown = FamilyManager.getFamily(new AllOfComponents(typeof(TMP_Dropdown)));
	private readonly Family f_inputfield = FamilyManager.getFamily(new AllOfComponents(typeof(TMP_InputField)));
	private readonly Family f_inputfieldCaret = FamilyManager.getFamily(new AllOfComponents(typeof(TMP_SelectionCaret)));
	private readonly Family f_buttons = FamilyManager.getFamily(new AllOfComponents(typeof(Button)), new AnyOfTags("DefaultButton"));
	private readonly Family f_icons = FamilyManager.getFamily(new AnyOfComponents(typeof(Button), typeof(Selectable), typeof(Image)), new AnyOfTags("UI_Icon"));
	private readonly Family f_buttonsPlay = FamilyManager.getFamily(new AllOfComponents(typeof(Button)), new AnyOfTags("PlayButton"));
	private readonly Family f_buttonsPause = FamilyManager.getFamily(new AllOfComponents(typeof(Button)), new AnyOfTags("PauseButton"));
	private readonly Family f_buttonsStop = FamilyManager.getFamily(new AllOfComponents(typeof(Button)), new AnyOfTags("StopButton", "ResetButton", "RemoveButton"));
	private readonly Family f_selectable = FamilyManager.getFamily(new AnyOfComponents(typeof(Button), typeof(TMP_Dropdown), typeof(Toggle), typeof(Scrollbar), typeof(Selectable)), new NoneOfComponents(typeof(TextMeshProUGUI), typeof(LibraryItemRef), typeof(ElementToDrag)));
	private readonly Family f_SyncSelectedColor = FamilyManager.getFamily(new AllOfComponents(typeof(Image)), new AnyOfTags("UI_SyncSelectedColor"));
	private readonly Family f_panels1 = FamilyManager.getFamily(new AllOfComponents(typeof(Image)), new AnyOfTags("UI_Panel"));
	private readonly Family f_panels2 = FamilyManager.getFamily(new AllOfComponents(typeof(Image)), new AnyOfTags("UI_Panel2"));
	private readonly Family f_panels3 = FamilyManager.getFamily(new AllOfComponents(typeof(Image)), new AnyOfTags("UI_Panel3"));
	private readonly Family f_borders = FamilyManager.getFamily(new AllOfComponents(typeof(Image)), new AnyOfTags("UI_Border"));
	private readonly Family f_scrollbar = FamilyManager.getFamily(new AllOfComponents(typeof(Scrollbar), typeof(Image)));
	private readonly Family f_scrollview = FamilyManager.getFamily(new AllOfComponents(typeof(ScrollRect), typeof(Image)), new NoneOfComponents(typeof(AutoBind))); // Le Autobind permet d'exclure les scrollRect contenus dans des dropdown
	private readonly Family f_toggle = FamilyManager.getFamily(new AllOfComponents(typeof(Toggle)), new NoneOfTags("UI_Avatar"));
	private readonly Family f_tooltip = FamilyManager.getFamily(new AllOfComponents(typeof(Tooltip), typeof(Image)));
	private readonly Family f_blocks = FamilyManager.getFamily(new AnyOfComponents(typeof(Selectable), typeof(Image)), new AnyOfTags("UI_Action", "UI_Control", "UI_Operator", "UI_Captor"));
	private readonly Family f_dropArea = FamilyManager.getFamily(new AnyOfComponents(typeof(DropZone), typeof(ReplacementSlot))); // Les drops zones et les replacement slots
	private readonly Family f_highlightable = FamilyManager.getFamily(new AnyOfComponents(typeof(Highlightable), typeof(LibraryItemRef)));
	private readonly Family f_tileSelection = FamilyManager.getFamily(new AllOfComponents(typeof(SpriteRenderer)), new AnyOfTags("TileSelection"));
	private readonly Family f_conditionNotif = FamilyManager.getFamily(new AnyOfComponents(typeof(Image)), new AnyOfTags("ConditionNotif"));
	private readonly Family f_canvasScaler = FamilyManager.getFamily(new AllOfComponents(typeof(CanvasScaler)));
	private readonly Family f_avatarTarget = FamilyManager.getFamily(new AllOfComponents(typeof(Image)), new AnyOfTags("UI_AvatarTarget"));
	private readonly Family f_animations = FamilyManager.getFamily(new AllOfComponents(typeof(Animation)));


	public static SettingsManager instance;

	[DllImport("__Internal")]
	private static extern bool IsMobileDevice(); // call javascript

	[DllImport("__Internal")]
	private static extern bool ClearPlayerPrefs(); // call javascript

	[DllImport("__Internal")]
	private static extern void Save(string content, string defaultName); // call javascript

	private DefaultSettingsValues ds;
	private CurrentSettingsValues cs;
	public Transform settingsWindow;
	private Transform settingsContent;
	private FlexibleColorPicker flexibleColorPicker;
	public Selectable LoadingLogs;
	public bool settingsUpdated = false;

	private GameData gameData;
    private UserData userData;

	private JArray presetSettings;


    private int lastWidth;
    private int lastHeight;

    public SettingsManager()
	{
		instance = this;
	}

	protected override void onStart()
	{
		GameObject gd = GameObject.Find("GameData");
		if (gd != null)
		{
			gameData = gd.GetComponent<GameData>();
			userData = gd.GetComponent<UserData>();

			settingsContent = settingsWindow.Find("BackgroundPanel/Scroll View/Viewport/Content");
			flexibleColorPicker = settingsWindow.GetComponentInChildren<FlexibleColorPicker>(true);
			ds = settingsWindow.GetComponent<DefaultSettingsValues>();
			cs = settingsWindow.GetComponent<CurrentSettingsValues>();

			if (Application.platform == RuntimePlatform.WebGLPlayer && ClearPlayerPrefs())
			{
				PlayerPrefs.DeleteAll();
                PlayerPrefs.Save();
				Debug.Log("PlayerPrefs cleared");
            }

            lastWidth = Screen.width;
            lastHeight = Screen.height;

            LoadPlayerPrefs();
            SaveParameters();

            f_allTexts.addEntryCallback(delegate (GameObject go) { SyncColor_Text(go); });
			f_allTexts.addEntryCallback(SyncSpacing_Text);
			f_textsSelectable.addEntryCallback(delegate (GameObject go) { SyncColor_Text(go); });
			f_modifiableFonts.addEntryCallback(SyncFont);
			f_fixedFonts.addEntryCallback(FixFont);
			f_dropdown.addEntryCallback(delegate (GameObject go) { SyncColor_Dropdown(go); });
			f_inputfield.addEntryCallback(delegate (GameObject go) {
				Sync_Inputfield(go); // gère le normal, selected, placeholder, selection et carret
				SyncHighlightedColor(go);
				SyncPressedColor(go);
				SyncDisabledColor(go);
			});
			f_inputfieldCaret.addEntryCallback(Sync_CaretHeight);
			f_buttons.addEntryCallback(delegate (GameObject go) { SyncNormalColor(go, cs.values.currentNormalColor_Button); });
			f_icons.addEntryCallback(delegate (GameObject go) { SyncIconColor(go, cs.values.currentColor_Icon); });
			f_buttonsPlay.addEntryCallback(delegate (GameObject go) { SyncNormalColor(go, cs.values.currentPlayButtonColor); });
			f_buttonsPause.addEntryCallback(delegate (GameObject go) { SyncNormalColor(go, cs.values.currentPauseButtonColor); });
			f_buttonsStop.addEntryCallback(delegate (GameObject go) { SyncNormalColor(go, cs.values.currentStopButtonColor); });
			f_selectable.addEntryCallback(delegate (GameObject go) {
				SyncHighlightedColor(go);
				SyncPressedColor(go);
				SyncSelectedColor(go);
				SyncDisabledColor(go);
			});
			f_SyncSelectedColor.addEntryCallback(delegate (GameObject go) { SyncGraphicColor(go, cs.values.currentSelectedColor); });
			f_panels1.addEntryCallback(delegate (GameObject go) { SyncColor_Panel(go); });
			f_panels2.addEntryCallback(delegate (GameObject go) { SyncGraphicColor(go, cs.values.currentColor_Panel2); });
			f_panels3.addEntryCallback(delegate (GameObject go) { SyncGraphicColor(go, cs.values.currentColor_Panel3); });
			f_borders.addEntryCallback(delegate (GameObject go) { SyncBorderProperties(go); });
			f_scrollbar.addEntryCallback(delegate (GameObject go) { SyncNormalColor(go, cs.values.currentNormalColor_Scrollbar); });
			f_scrollbar.addEntryCallback(delegate (GameObject go) { SyncGraphicColor(go, cs.values.currentBackgroundColor_Scrollbar); });
			f_scrollview.addEntryCallback(delegate (GameObject go) { SyncGraphicColor(go, cs.values.currentBackgroundColor_Scrollview); });
			f_toggle.addEntryCallback(delegate (GameObject go) { SyncNormalColor(go, cs.values.currentNormalColor_Toggle); });
			f_tooltip.addEntryCallback(delegate (GameObject go) { SyncGraphicColor(go, cs.values.currentColor_Tooltip); });
			f_blocks.addEntryCallback(delegate (GameObject go) { SyncBlockColor(go); });
			f_dropArea.addEntryCallback(delegate (GameObject go) { SyncDropAreaColor(go); });
			f_highlightable.addEntryCallback(delegate (GameObject go) { SetHighlightingColor(go); });
			f_tileSelection.addEntryCallback(delegate (GameObject go) { SyncTileColor(go); });
			f_conditionNotif.addEntryCallback(delegate (GameObject go) { SyncConditionNotif(go); });

			f_settingsOpened.addEntryCallback(delegate (GameObject unused) { SyncSettingsUI(); });

            f_animations.addEntryCallback(delegate (GameObject go) { ApplyAnimation(go); });


            MainLoop.instance.StartCoroutine(WaitLocalizationLoaded());

            presetSettings = JArray.Parse(Resources.Load<TextAsset>("AccessPresets").text);
        }
	}

	protected override void onProcess(int familiesUpdateCount)
	{
        if ((Screen.width != lastWidth || Screen.height != lastHeight) && cs != null)
        {
            lastWidth = Screen.width;
            lastHeight = Screen.height;
            UpdateSafeArea();
        }
    }

    // Positionnement du safe area (très utile pour le mobile pour ne pas que la zone du jeu soit positionnée sur des zones difficiles d'accès => coin arrondi du smartphone ou sous la caméra...)
    private void UpdateSafeArea()
    {
        foreach (GameObject scalerGo in f_canvasScaler)
		{
			RectTransform safeArea = scalerGo.transform.Find("SafeArea") as RectTransform;
			if (safeArea != null)
			{
				safeArea.offsetMin = new Vector2(Screen.safeArea.x, Screen.safeArea.y) / cs.values.currentUIScale;
				safeArea.offsetMax = new Vector2(-Screen.width + Screen.safeArea.x + Screen.safeArea.width, -Screen.height + Screen.safeArea.y + Screen.safeArea.height) / cs.values.currentUIScale;
			}
            RectTransform maskUp = scalerGo.transform.Find("MaskUp") as RectTransform;
			if (maskUp != null)
				maskUp.sizeDelta = new Vector2(maskUp.sizeDelta.x, (Screen.height - Screen.safeArea.y - Screen.safeArea.height) / cs.values.currentUIScale);
            RectTransform maskDown = scalerGo.transform.Find("MaskDown") as RectTransform;
            if (maskDown != null)
                maskDown.sizeDelta = new Vector2(maskDown.sizeDelta.x, Screen.safeArea.y / cs.values.currentUIScale);
            RectTransform maskLeft = scalerGo.transform.Find("MaskLeft") as RectTransform;
            if (maskLeft != null)
                maskLeft.sizeDelta = new Vector2(Screen.safeArea.x / cs.values.currentUIScale, maskLeft.sizeDelta.y);
            RectTransform maskRight = scalerGo.transform.Find("MaskRight") as RectTransform;
            if (maskRight != null)
                maskRight.sizeDelta = new Vector2((Screen.width - Screen.safeArea.x - Screen.safeArea.width) / cs.values.currentUIScale, maskRight.sizeDelta.y);
        }
    }

    private IEnumerator WaitLocalizationLoaded()
	{
		yield return new WaitWhile (() => f_localizationLoaded.Count == 0);
		ApplySettings();
	}

	private void InitSkillsRepositories()
	{
		Transform skillsRepoDropdown = settingsContent.Find("SectionLang/GridContainer/Grid/SkillsDropdown");
		if (skillsRepoDropdown != null)
		{
			TMP_Dropdown dropdown = skillsRepoDropdown.GetComponentInChildren<TMP_Dropdown>(true);
			dropdown.ClearOptions();
            // add referential to dropdown
            List<TMP_Dropdown.OptionData> referentials = new List<TMP_Dropdown.OptionData>();
            foreach (RawListComp rlc in gameData.rawReferentials.referentials)
                referentials.Add(new TMP_Dropdown.OptionData(rlc.name));

            if (referentials.Count > 0)
            {
                dropdown.AddOptions(referentials);
                dropdown.value = cs.values.currentSkillsRepository;
            }
		}
    }

    private void ApplySettings()
    {
		SyncColors();
        SetSkillsRepository(cs.values.currentSkillsRepository);
        SetQualitySetting(cs.values.currentQuality);
		SyncCanvasScaler();
		SetWallTransparency(cs.values.currentWallTransparency);
		SetGameView(cs.values.currentGameView);
		SetAnimation(cs.values.currentAnimation);
		SyncFonts(cs.values.currentFont);
		SetCaretWidth(cs.values.currentCaretWidth);
		SetCaretHeight(cs.values.currentCaretHeight);
		SetCharSpacing(cs.values.currentCharSpacing);
		SetWordSpacing(cs.values.currentWordSpacing);
		SetLineSpacing(cs.values.currentLineSpacing);
		SetParagraphSpacing(cs.values.currentParagraphSpacing);
		SetDoubleClickDelay(cs.values.currentDoubleClickDelay.ToString());
        SetLongClickDelay(cs.values.currentLongClickDelay.ToString());
        SetAutoClick(cs.values.currentAutoClick);
        SetAutoClickDelay(cs.values.currentAutoClickDelay.ToString());
    }

	private void SyncColors()
	{
		SyncColor(f_allTexts, SyncColor_Text);
		SyncLocalization.instance.SyncLocale(); // because it change colors
		SyncColor(f_dropdown, SyncColor_Dropdown);
		SyncColor(f_inputfield, Sync_Inputfield);
		SyncColor(f_inputfield, SyncHighlightedColor);
		SyncColor(f_inputfield, SyncPressedColor);
		SyncColor(f_inputfield, SyncDisabledColor);
		SyncColor(f_buttons, SyncNormalColor, cs.values.currentNormalColor_Button);
		SyncColor(f_icons, SyncIconColor, cs.values.currentColor_Icon);
		SyncColor(f_buttonsPlay, SyncNormalColor, cs.values.currentPlayButtonColor);
		SyncColor(f_buttonsPause, SyncNormalColor, cs.values.currentPauseButtonColor);
		SyncColor(f_buttonsStop, SyncNormalColor, cs.values.currentStopButtonColor);
		SyncColor(f_selectable, SyncHighlightedColor);
		SyncColor(f_selectable, SyncPressedColor);
		SyncColor(f_selectable, SyncSelectedColor);
		SyncColor(f_selectable, SyncDisabledColor);
		SyncColor(f_SyncSelectedColor, SyncGraphicColor, cs.values.currentSelectedColor);
		SyncColor(f_panels1, SyncColor_Panel);
		SyncColor(f_panels2, SyncGraphicColor, cs.values.currentColor_Panel2);
		SyncColor(f_panels3, SyncGraphicColor, cs.values.currentColor_Panel3);
		SyncColor(f_borders, SyncBorderProperties);
		SyncColor(f_scrollbar, SyncNormalColor, cs.values.currentNormalColor_Scrollbar);
		SyncColor(f_scrollbar, SyncGraphicColor, cs.values.currentBackgroundColor_Scrollbar);
		SyncColor(f_scrollview, SyncGraphicColor, cs.values.currentBackgroundColor_Scrollview);
		SyncColor(f_toggle, SyncNormalColor, cs.values.currentNormalColor_Toggle);
		SyncColor(f_tooltip, SyncGraphicColor, cs.values.currentColor_Tooltip);
		SyncColor(f_blocks, SyncBlockColor);
		SyncColor(f_dropArea, SyncDropAreaColor);
		SyncColor(f_highlightable, SetHighlightingColor);
		SyncColor(f_tileSelection, SyncTileColor);
		SyncColor(f_conditionNotif, SyncConditionNotif);
	}

	private float ComputeUIScale()
	{
        return (float)Math.Max(ds.defaultUIScale, Math.Round((float)Screen.width / 1280, 2)) * (Application.platform == RuntimePlatform.WebGLPlayer && IsMobileDevice() ? 2 : 1); // do not reduce scale under defaultUIScale and multiply scale for definition higher than 1280. Sur mobile on multiplie l'echelle par deux
    }

	// lit les PlayerPrefs et initialise les currentSettingsValues
	private void LoadPlayerPrefs()
	{
		// Voir SyncLocalization pour la gestion de la langue
		cs.values.currentSkillsRepository = PlayerPrefs.GetInt("skillsRepository", ds.defaultSkillsRepository);

        // Pour la qualité comme c'est dépendant du device et non du profil de l'utilisateur, on ne récupère pas la valeur par défaut du DefaultSettingsValue
        // Si la qualité est présente dans les PlayerPrefs cela signifie que le jeu a déjà tourné sur ce device, donc on se repositionne sur la dernière qualité sélectionnée
        // Si la qualité n'est pas définie c'est que le jeu n'a jamais tourné sur ce device (ou le paramètre "clear" a été utilisé dans l'url), on reset la qualité en fonction du device : Low sur mobile et Ultra sur desktop.
        if (PlayerPrefs.HasKey("quality"))
            Debug.Log("PlayerPrefs defined, use quality from PlayerPrefs");
        else
            Debug.Log("PlayerPrefs NOT defined, set default quality to " + (Application.platform == RuntimePlatform.WebGLPlayer && IsMobileDevice() ? "Mobile" : "Desktop"));
        cs.values.currentQuality = PlayerPrefs.GetInt("quality", Application.platform == RuntimePlatform.WebGLPlayer && IsMobileDevice() ? 0 : 2);
		Debug.Log("New quality level : " + cs.values.currentQuality);

        // définition de la taille de l'interface
        cs.values.currentUIScale = PlayerPrefs.GetFloat("UIScale", ComputeUIScale());
		SyncCanvasScaler();
		cs.values.currentWallTransparency = PlayerPrefs.GetInt("wallTransparency", ds.defaultWallTransparency);
		cs.values.currentCameraTracking = PlayerPrefs.GetInt("cameraTracking", ds.defaultCameraTracking);
		cs.values.currentAnimation = PlayerPrefs.GetInt("animation", ds.defaultAnimation);
		cs.values.currentGameView = PlayerPrefs.GetInt("orthographicView", ds.defaultGameView);
		cs.values.currentTooltipView = PlayerPrefs.GetInt("tooltipView", ds.defaultTooltipView);
        cs.values.currentAutoHideTooltip = PlayerPrefs.GetInt("autoHideTooltip", Application.platform == RuntimePlatform.WebGLPlayer && IsMobileDevice() ? 1 : ds.defaultAutoHideTooltip);

        cs.values.currentFont = PlayerPrefs.GetInt("font", ds.defaultFont);
		cs.values.currentCaretWidth = PlayerPrefs.GetInt("caretWidth", ds.defaultCaretWidth);
		cs.values.currentCaretHeight = PlayerPrefs.GetFloat("caretHeight", ds.defaultCaretHeight);
		cs.values.currentCharSpacing = PlayerPrefs.GetFloat("charSpacing", ds.defaultCharSpacing);
		cs.values.currentWordSpacing = PlayerPrefs.GetFloat("wordSpacing", ds.defaultWordSpacing);
		cs.values.currentLineSpacing = PlayerPrefs.GetFloat("lineSpacing", ds.defaultLineSpacing);
		cs.values.currentParagraphSpacing = PlayerPrefs.GetFloat("paragraphSpacing", ds.defaultParagraphSpacing);

		cs.values.currentDoubleClickDelay = PlayerPrefs.GetFloat("doubleClickDelay", ds.defaultDoubleClickDelay);
        cs.values.currentLongClickDelay = PlayerPrefs.GetFloat("longClickDelay", ds.defaultLongClickDelay);
        cs.values.currentAutoClick = PlayerPrefs.GetInt("autoClick", ds.defaultAutoClick);
        cs.values.currentAutoClickDelay = PlayerPrefs.GetFloat("autoClickDelay", ds.defaultAutoClickDelay);

        // Synchronisation de la couleur des textes
        ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("TextColorNormal", ColorUtility.ToHtmlStringRGBA(ds.defaultNormalColor_Text)), out cs.values.currentNormalColor_Text);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("TextColorSelected", ColorUtility.ToHtmlStringRGBA(ds.defaultSelectedColor_Text)), out cs.values.currentSelectedColor_Text);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("PlaceholderColor", ColorUtility.ToHtmlStringRGBA(ds.defaultPlaceholderColor)), out cs.values.currentPlaceholderColor);
		// Synchronisation de la couleur des dropdown
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("DropdownColorNormal", ColorUtility.ToHtmlStringRGBA(ds.defaultNormalColor_Dropdown)), out cs.values.currentNormalColor_Dropdown);
		// Synchronisation de la couleur des inputfield
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("InputfieldColorNormal", ColorUtility.ToHtmlStringRGBA(ds.defaultNormalColor_Inputfield)), out cs.values.currentNormalColor_Inputfield);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("InputfieldColorSelected", ColorUtility.ToHtmlStringRGBA(ds.defaultSelectedColor_Inputfield)), out cs.values.currentSelectedColor_Inputfield);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("InputfieldColorSelection", ColorUtility.ToHtmlStringRGBA(ds.defaultSelectionColor_Inputfield)), out cs.values.currentSelectionColor_Inputfield);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("InputfieldColorCaret", ColorUtility.ToHtmlStringRGBA(ds.defaultCaretColor_Inputfield)), out cs.values.currentCaretColor_Inputfield);
		// Synchronisation de la couleur des bouttons
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("ButtonColorNormal", ColorUtility.ToHtmlStringRGBA(ds.defaultNormalColor_Button)), out cs.values.currentNormalColor_Button);
		// Synchronisation de la couleur des highlighted
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("HighlightedColor", ColorUtility.ToHtmlStringRGBA(ds.defaultHighlightedColor)), out cs.values.currentHighlightedColor);
		// Synchronisation de la couleur des pressed
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("PressedColor", ColorUtility.ToHtmlStringRGBA(ds.defaultPressedColor)), out cs.values.currentPressedColor);
		// Synchronisation de la couleur des selected
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("SelectedColor", ColorUtility.ToHtmlStringRGBA(ds.defaultSelectedColor)), out cs.values.currentSelectedColor);
		// Synchronisation de la couleur des disabled
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("DisabledColor", ColorUtility.ToHtmlStringRGBA(ds.defaultDisabledColor)), out cs.values.currentDisabledColor);
		// Synchronisation de la couleur des bouttons icônes
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("IconColor", ColorUtility.ToHtmlStringRGBA(ds.defaultColor_Icon)), out cs.values.currentColor_Icon);
		// Synchronisation de la couleur des panels
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("Panel1Color", ColorUtility.ToHtmlStringRGBA(ds.defaultColor_Panel1)), out cs.values.currentColor_Panel1);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("Panel2Color", ColorUtility.ToHtmlStringRGBA(ds.defaultColor_Panel2)), out cs.values.currentColor_Panel2);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("Panel3Color", ColorUtility.ToHtmlStringRGBA(ds.defaultColor_Panel3)), out cs.values.currentColor_Panel3);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("PanelColorTexture", ColorUtility.ToHtmlStringRGBA(ds.defaultColor_PanelTexture)), out cs.values.currentColor_PanelTexture);
		// Synchronisation des propriétés de bordure
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("BorderColor", ColorUtility.ToHtmlStringRGBA(ds.defaultColor_Border)), out cs.values.currentColor_Border);
		cs.values.currentBorderThickness = PlayerPrefs.GetFloat("BorderThickness", ds.defaultBorderThickness);
		// Synchronisation de la couleur des scrollbars
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("ScrollbarColorNormal", ColorUtility.ToHtmlStringRGBA(ds.defaultNormalColor_Scrollbar)), out cs.values.currentNormalColor_Scrollbar);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("ScrollbarColorBackground", ColorUtility.ToHtmlStringRGBA(ds.defaultBackgroundColor_Scrollbar)), out cs.values.currentBackgroundColor_Scrollbar);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("ScrollviewColor", ColorUtility.ToHtmlStringRGBA(ds.defaultBackgroundColor_Scrollview)), out cs.values.currentBackgroundColor_Scrollview);
		// Synchronisation de la couleur des toggles
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("ToggleColorNormal", ColorUtility.ToHtmlStringRGBA(ds.defaultNormalColor_Toggle)), out cs.values.currentNormalColor_Toggle);
		// Synchronisation de la couleur des tooltip
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("TooltipColor", ColorUtility.ToHtmlStringRGBA(ds.defaultColor_Tooltip)), out cs.values.currentColor_Tooltip);

		// Synchronisation des couleurs du player
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("PlayColor", ColorUtility.ToHtmlStringRGBA(ds.defaultPlayButtonColor)), out cs.values.currentPlayButtonColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("PauseColor", ColorUtility.ToHtmlStringRGBA(ds.defaultPauseButtonColor)), out cs.values.currentPauseButtonColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("StopColor", ColorUtility.ToHtmlStringRGBA(ds.defaultStopButtonColor)), out cs.values.currentStopButtonColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("ActionBlockColor", ColorUtility.ToHtmlStringRGBA(ds.defaultActionBlockColor)), out cs.values.currentActionBlockColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("ControlBlockColor", ColorUtility.ToHtmlStringRGBA(ds.defaultControlBlockColor)), out cs.values.currentControlBlockColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("OperatorBlockColor", ColorUtility.ToHtmlStringRGBA(ds.defaultOperatorBlockColor)), out cs.values.currentOperatorBlockColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("CaptorBlockColor", ColorUtility.ToHtmlStringRGBA(ds.defaultCaptorBlockColor)), out cs.values.currentCaptorBlockColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("DropAreaColor", ColorUtility.ToHtmlStringRGBA(ds.defaultDropAreaColor)), out cs.values.currentDropAreaColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("HighlightingColor", ColorUtility.ToHtmlStringRGBA(ds.defaultHighlightingColor)), out cs.values.currentHighlightingColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("CaptorTrueColor", ColorUtility.ToHtmlStringRGBA(ds.defaultCaptorTrueColor)), out cs.values.currentCaptorTrueColor);
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("CaptorFalseColor", ColorUtility.ToHtmlStringRGBA(ds.defaultCaptorFalseColor)), out cs.values.currentCaptorFalseColor); 
		ColorUtility.TryParseHtmlString("#" + PlayerPrefs.GetString("WrongAssociation", ColorUtility.ToHtmlStringRGBA(ds.defaultWrongAssociationColor)), out cs.values.currentWrongAssociationColor);
	}

	// initialise l'UI des settings à partir des currentSettingsValues
	private void SyncSettingsUI()
	{
		// Voir SyncLocalization pour la gestion de la langue
		InitSkillsRepositories();
        settingsContent.Find("SectionLang/GridContainer/Grid/SkillsDropdown").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentSkillsRepository;
        settingsContent.Find("SectionGraphic/GridContainer/Grid/Quality").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentQuality;
		ds.UIScale.text = cs.values.currentUIScale + "";
		settingsContent.Find("SectionGraphic/GridContainer/Grid/WallTransparency").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentWallTransparency;
		settingsContent.Find("SectionGraphic/GridContainer/Grid/CameraTracking").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentCameraTracking;
		settingsContent.Find("SectionGraphic/GridContainer/Grid/GameView").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentGameView;
		settingsContent.Find("SectionGraphic/GridContainer/Grid/Tooltip").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentTooltipView;
        settingsContent.Find("SectionGraphic/GridContainer/Grid/AutoHideTooltip").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentAutoHideTooltip;
        settingsContent.Find("SectionGraphic/GridContainer/Grid/Animation").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentAnimation;

        settingsContent.Find("SectionText/GridContainer/Grid/FontDropdown").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentFont;
		settingsContent.Find("SectionText/GridContainer/Grid/CaretWidth").GetComponentInChildren<TMP_InputField>().text = cs.values.currentCaretWidth.ToString();
		settingsContent.Find("SectionText/GridContainer/Grid/CaretHeight").GetComponentInChildren<TMP_InputField>().text = cs.values.currentCaretHeight.ToString();
		settingsContent.Find("SectionText/GridContainer/Grid/CharSpacing").GetComponentInChildren<TMP_InputField>().text = cs.values.currentCharSpacing.ToString();
		settingsContent.Find("SectionText/GridContainer/Grid/WordSpacing").GetComponentInChildren<TMP_InputField>().text = cs.values.currentWordSpacing.ToString();
		settingsContent.Find("SectionText/GridContainer/Grid/LineSpacing").GetComponentInChildren<TMP_InputField>().text = cs.values.currentLineSpacing.ToString();
		settingsContent.Find("SectionText/GridContainer/Grid/ParagraphSpacing").GetComponentInChildren<TMP_InputField>().text = cs.values.currentParagraphSpacing.ToString();

        settingsContent.Find("SectionInteraction/GridContainer/Grid/DoubleClickDelay").GetComponentInChildren<TMP_InputField>().text = cs.values.currentDoubleClickDelay.ToString();
        settingsContent.Find("SectionInteraction/GridContainer/Grid/LongClickDelay").GetComponentInChildren<TMP_InputField>().text = cs.values.currentLongClickDelay.ToString();
        settingsContent.Find("SectionInteraction/GridContainer/Grid/AutoClick").GetComponentInChildren<TMP_Dropdown>().value = cs.values.currentAutoClick;
        settingsContent.Find("SectionInteraction/GridContainer/Grid/AutoClickDelay").GetComponentInChildren<TMP_InputField>().text = cs.values.currentAutoClickDelay.ToString();

        // Synchronisation de la couleur des textes
        settingsContent.Find("SectionColor/GridContainer/Grid/ColorTextNormal/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentNormalColor_Text;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorTextSelected/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentSelectedColor_Text;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorPlaceholder/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentPlaceholderColor;
		// Synchronisation de la couleur des dropdown
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorDropdownNormal/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentNormalColor_Dropdown;
		// Synchronisation de la couleur des inputfield
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorInputfieldNormal/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentNormalColor_Inputfield;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorInputfieldSelected/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentSelectedColor_Inputfield;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorInputfieldSelection/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentSelectionColor_Inputfield;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorInputfieldCaret/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentCaretColor_Inputfield;
		// Synchronisation de la couleur des bouttons
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorButtonNormal/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentNormalColor_Button;
		// Synchronisation de la couleur des highlighted
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorHighlighted/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentHighlightedColor;
		// Synchronisation de la couleur des pressed
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorPressed/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentPressedColor;
		// Synchronisation de la couleur des selected
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorSelected/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentSelectedColor;
		// Synchronisation de la couleur des disabled
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorDisabled/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentDisabledColor;
		// Synchronisation de la couleur des bouttons icônes
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorIcon/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentColor_Icon;
		// Synchronisation de la couleur des panels
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorPanel1/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentColor_Panel1;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorPanel2/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentColor_Panel2;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorPanel3/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentColor_Panel3;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorPanelTexture/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentColor_PanelTexture;
		// Synchronisation des propriétés de bordure
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorBorder/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentColor_Border;
		settingsContent.Find("SectionColor/GridContainer/Grid/ThicknessBorder").GetComponentInChildren<TMP_InputField>().text = cs.values.currentBorderThickness.ToString();
		// Synchronisation de la couleur des scrollbars
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorScrollbarNormal/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentNormalColor_Scrollbar;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorScrollbarBackground/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentBackgroundColor_Scrollbar;
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorScrollview/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentBackgroundColor_Scrollview;
		// Synchronisation de la couleur des toggles
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorToggleNormal/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentNormalColor_Toggle;
		// Synchronisation de la couleur des tooltip
		settingsContent.Find("SectionColor/GridContainer/Grid/ColorTooltip/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentColor_Tooltip;

		// Synchronisation des couleurs du player
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorPlayButton/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentPlayButtonColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorPauseButton/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentPauseButtonColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorStopButton/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentStopButtonColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorActionBlock/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentActionBlockColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorControlBlock/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentControlBlockColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorOperatorBlock/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentOperatorBlockColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorCaptorBlock/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentCaptorBlockColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorDropArea/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentDropAreaColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorHighlighting/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentHighlightingColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorCaptorTrue/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentCaptorTrueColor;
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorCaptorFalse/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentCaptorFalseColor; 
		settingsContent.Find("PlayerColors/GridContainer/Grid/ColorWrongAssociation/ButtonWithBorder").GetComponent<Image>().color = cs.values.currentWrongAssociationColor;
	}

	// See CloseSettings button in SettingsWindows prefab
	public void SaveParameters()
	{
		// Voir SyncLocalization pour la gestion de la langue
		PlayerPrefs.SetInt("skillsRepository", cs.values.currentSkillsRepository);
        PlayerPrefs.SetInt("quality", cs.values.currentQuality);
        PlayerPrefs.SetFloat("UIScale", cs.values.currentUIScale);
		PlayerPrefs.SetInt("wallTransparency", cs.values.currentWallTransparency);
		PlayerPrefs.SetInt("cameraTracking", cs.values.currentCameraTracking);
		PlayerPrefs.SetInt("animation", cs.values.currentAnimation);
		PlayerPrefs.SetInt("orthographicView", cs.values.currentGameView);
		PlayerPrefs.SetInt("tooltipView", cs.values.currentTooltipView);
        PlayerPrefs.SetInt("autoHideTooltip", cs.values.currentAutoHideTooltip);
        PlayerPrefs.SetInt("font", cs.values.currentFont);
		PlayerPrefs.SetFloat("caretWidth", cs.values.currentCaretWidth);
		PlayerPrefs.SetFloat("caretHeight", cs.values.currentCaretHeight);
		PlayerPrefs.SetFloat("charSpacing", cs.values.currentCharSpacing);
		PlayerPrefs.SetFloat("wordSpacing", cs.values.currentWordSpacing);
		PlayerPrefs.SetFloat("lineSpacing", cs.values.currentLineSpacing);
		PlayerPrefs.SetFloat("paragraphSpacing", cs.values.currentParagraphSpacing);
		PlayerPrefs.SetFloat("doubleClickDelay", cs.values.currentDoubleClickDelay);
        PlayerPrefs.SetFloat("longClickDelay", cs.values.currentLongClickDelay);
        PlayerPrefs.SetInt("autoClick", cs.values.currentAutoClick);
        PlayerPrefs.SetFloat("autoClickDelay", cs.values.currentAutoClickDelay);
        PlayerPrefs.SetString("TextColorNormal", ColorUtility.ToHtmlStringRGBA(cs.values.currentNormalColor_Text));
		PlayerPrefs.SetString("TextColorSelected", ColorUtility.ToHtmlStringRGBA(cs.values.currentSelectedColor_Text));
		PlayerPrefs.SetString("PlaceholderColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentPlaceholderColor));
		PlayerPrefs.SetString("DropdownColorNormal", ColorUtility.ToHtmlStringRGBA(cs.values.currentNormalColor_Dropdown));
		PlayerPrefs.SetString("InputfieldColorNormal", ColorUtility.ToHtmlStringRGBA(cs.values.currentNormalColor_Inputfield));
		PlayerPrefs.SetString("InputfieldColorSelected", ColorUtility.ToHtmlStringRGBA(cs.values.currentSelectedColor_Inputfield));
		PlayerPrefs.SetString("InputfieldColorSelection", ColorUtility.ToHtmlStringRGBA(cs.values.currentSelectionColor_Inputfield));
		PlayerPrefs.SetString("InputfieldColorCaret", ColorUtility.ToHtmlStringRGBA(cs.values.currentCaretColor_Inputfield));
		PlayerPrefs.SetString("ButtonColorNormal", ColorUtility.ToHtmlStringRGBA(cs.values.currentNormalColor_Button));
		PlayerPrefs.SetString("HighlightedColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentHighlightedColor));
		PlayerPrefs.SetString("PressedColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentPressedColor));
		PlayerPrefs.SetString("SelectedColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentSelectedColor));
		PlayerPrefs.SetString("DisabledColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentDisabledColor));
		PlayerPrefs.SetString("IconColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentColor_Icon));
		PlayerPrefs.SetString("Panel1Color", ColorUtility.ToHtmlStringRGBA(cs.values.currentColor_Panel1));
		PlayerPrefs.SetString("Panel2Color", ColorUtility.ToHtmlStringRGBA(cs.values.currentColor_Panel2));
		PlayerPrefs.SetString("Panel3Color", ColorUtility.ToHtmlStringRGBA(cs.values.currentColor_Panel3));
		PlayerPrefs.SetString("PanelColorTexture", ColorUtility.ToHtmlStringRGBA(cs.values.currentColor_PanelTexture));
		PlayerPrefs.SetString("BorderColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentColor_Border));
		PlayerPrefs.SetFloat("BorderThickness", cs.values.currentBorderThickness);
		PlayerPrefs.SetString("ScrollbarColorNormal", ColorUtility.ToHtmlStringRGBA(cs.values.currentNormalColor_Scrollbar));
		PlayerPrefs.SetString("ScrollbarColorBackground", ColorUtility.ToHtmlStringRGBA(cs.values.currentBackgroundColor_Scrollbar));
		PlayerPrefs.SetString("ScrollviewColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentBackgroundColor_Scrollview));
		PlayerPrefs.SetString("ToggleColorNormal", ColorUtility.ToHtmlStringRGBA(cs.values.currentNormalColor_Toggle));
		PlayerPrefs.SetString("TooltipColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentColor_Tooltip));
		PlayerPrefs.SetString("PlayColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentPlayButtonColor));
		PlayerPrefs.SetString("PauseColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentPauseButtonColor));
		PlayerPrefs.SetString("StopColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentStopButtonColor));
		PlayerPrefs.SetString("ActionBlockColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentActionBlockColor));
		PlayerPrefs.SetString("ControlBlockColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentControlBlockColor));
		PlayerPrefs.SetString("OperatorBlockColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentOperatorBlockColor));
		PlayerPrefs.SetString("CaptorBlockColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentCaptorBlockColor));
		PlayerPrefs.SetString("DropAreaColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentDropAreaColor));
		PlayerPrefs.SetString("HighlightingColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentHighlightingColor));
		PlayerPrefs.SetString("CaptorTrueColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentCaptorTrueColor));
		PlayerPrefs.SetString("CaptorFalseColor", ColorUtility.ToHtmlStringRGBA(cs.values.currentCaptorFalseColor)); 
		PlayerPrefs.SetString("WrongAssociation", ColorUtility.ToHtmlStringRGBA(cs.values.currentWrongAssociationColor));
		PlayerPrefs.Save();
	}

	// See CloseSettings button in SettingsWindows prefab
	public void SendUserData()
	{
		settingsUpdated = true;
		if (GBL_Interface.playerName != "") // Au cas où le joueur serait en train de jouer avec les paramètres avant de s'être identifié
			GameObjectManager.addComponent<SendUserData>(MainLoop.instance.gameObject);
	}

	// See ExportSettings button in SettingsWindows prefab
	public void ExportSettings()
	{
		string export = JsonUtility.ToJson(cs.values);
		if (Application.platform == RuntimePlatform.WebGLPlayer)
			Save(export, "SPY_settings.json");
		else
			Debug.Log(export);
	}

	public void OnPresetSelected(int selectedIndex) {
		if (selectedIndex == 0)
			return;
		else if (selectedIndex == 1)
            ResetParameters();
		else
			MergeSettings(presetSettings[selectedIndex-1]); 
	}

	// Fonction appelée depuis le javascript (voir Assets/WebGLTemplates/Custom/game.html) via le Wrapper du Système
	public void ImportSettingsFromJS(string content)
	{
		ImportSettings(JsonUtility.FromJson<Utility.JavaScriptData>(content).content);
	}

	public void ImportSettings(string content)
    {
		RawSettingsValues newSettings = JsonUtility.FromJson<RawSettingsValues>(content);
		if (newSettings != null)
		{
			settingsUpdated = true;
            // On traite le paramètre Quality différemment des autres paramètres, en effet ce paramètre est dépendant du dispositif et non du profil donc on sauvegarde le setting actuel...
            int oldQuality = cs.values.currentQuality;
			// ... on charge tous les settings...
            cs.values = newSettings;
			// ... et on restaure le paramètre Quality 
			cs.values.currentQuality = oldQuality;
			SaveParameters();
			ApplySettings();
		}
	}

    private void MergeSettings(JToken jSetting)
    {
        // Par cours de l'objet json pour appliquer les settings
        foreach (JToken jToken in jSetting)
        {
            // Récupération de la ième clé du json
            JProperty property = (JProperty)jToken;
            string key = property.Name;

            // On tente de retrouver dans les paramètres courants la propriété correspondante pour appliquer la valeur
            Type type = cs.values.GetType();
            FieldInfo field = type.GetField(key, BindingFlags.Public | BindingFlags.Instance);
			// si on le la trouve pas, on passe à la suivante
            if (field == null)
                continue;

			// On accède à la valeur du json et on tente de l'appliquer dans les paramètres courants
            try
            {
                if (key.Contains("Color"))
                {
                    Color color = property.Value.ToObject<Color>();
                    field.SetValue(cs.values, color);
                }
                else
                {
                    int value = (int)(property.Value);
                    field.SetValue(cs.values, value);	
                }
            }
            catch (Exception e)
            {
                Debug.LogWarning(
                    $"Merge Settings error '{key}' : {e.Message}"
                );
            }
        }
        SaveParameters();
        SyncSettingsUI(); // synchronise les menus des settings avec les bons paramètres
        ApplySettings();
    }

    private void ResetParameters()
	{
		// Volontairement on ne reset ni la langue ni la qualité
		cs.values.currentSkillsRepository = ds.defaultSkillsRepository;
        cs.values.currentUIScale = ComputeUIScale();
		cs.values.currentWallTransparency = ds.defaultWallTransparency;
		cs.values.currentCameraTracking = ds.defaultCameraTracking;
		cs.values.currentGameView = ds.defaultGameView;
		cs.values.currentAnimation = ds.defaultAnimation;
		cs.values.currentTooltipView = ds.defaultTooltipView;
        cs.values.currentAutoHideTooltip = ds.defaultAutoHideTooltip;
        cs.values.currentFont = ds.defaultFont;
		cs.values.currentCaretWidth = ds.defaultCaretWidth;
		cs.values.currentCaretHeight = ds.defaultCaretHeight;
		cs.values.currentCharSpacing = ds.defaultCharSpacing;
		cs.values.currentWordSpacing = ds.defaultWordSpacing;
		cs.values.currentLineSpacing = ds.defaultLineSpacing;
		cs.values.currentParagraphSpacing = ds.defaultParagraphSpacing;
		cs.values.currentDoubleClickDelay = ds.defaultDoubleClickDelay;
        cs.values.currentLongClickDelay = ds.defaultLongClickDelay;
        cs.values.currentAutoClick = ds.defaultAutoClick;
        cs.values.currentAutoClickDelay = ds.defaultAutoClickDelay;

        cs.values.currentNormalColor_Text = ds.defaultNormalColor_Text;
		cs.values.currentSelectedColor_Text = ds.defaultSelectedColor_Text;
		cs.values.currentPlaceholderColor = ds.defaultPlaceholderColor;
		cs.values.currentNormalColor_Dropdown = ds.defaultNormalColor_Dropdown;
		cs.values.currentNormalColor_Inputfield = ds.defaultNormalColor_Inputfield;
		cs.values.currentSelectedColor_Inputfield = ds.defaultSelectedColor_Inputfield;
		cs.values.currentSelectionColor_Inputfield = ds.defaultSelectionColor_Inputfield;
		cs.values.currentCaretColor_Inputfield = ds.defaultCaretColor_Inputfield;
		cs.values.currentNormalColor_Button = ds.defaultNormalColor_Button;
		cs.values.currentHighlightedColor = ds.defaultHighlightedColor;
		cs.values.currentPressedColor = ds.defaultPressedColor;
		cs.values.currentSelectedColor = ds.defaultSelectedColor;
		cs.values.currentDisabledColor = ds.defaultDisabledColor;
		cs.values.currentColor_Icon = ds.defaultColor_Icon;
		cs.values.currentColor_Panel1 = ds.defaultColor_Panel1;
		cs.values.currentColor_Panel2 = ds.defaultColor_Panel2;
		cs.values.currentColor_Panel3 = ds.defaultColor_Panel3;
		cs.values.currentColor_PanelTexture = ds.defaultColor_PanelTexture;
		cs.values.currentColor_Border = ds.defaultColor_Border;
		cs.values.currentBorderThickness = ds.defaultBorderThickness;
		cs.values.currentNormalColor_Scrollbar = ds.defaultNormalColor_Scrollbar;
		cs.values.currentBackgroundColor_Scrollbar = ds.defaultBackgroundColor_Scrollbar;
		cs.values.currentBackgroundColor_Scrollview = ds.defaultBackgroundColor_Scrollview;
		cs.values.currentNormalColor_Toggle = ds.defaultNormalColor_Toggle;
		cs.values.currentColor_Tooltip = ds.defaultColor_Tooltip;
		cs.values.currentPlayButtonColor = ds.defaultPlayButtonColor;
		cs.values.currentPauseButtonColor = ds.defaultPauseButtonColor;
		cs.values.currentStopButtonColor = ds.defaultStopButtonColor;
		cs.values.currentActionBlockColor = ds.defaultActionBlockColor;
		cs.values.currentControlBlockColor = ds.defaultControlBlockColor;
		cs.values.currentOperatorBlockColor = ds.defaultOperatorBlockColor;
		cs.values.currentCaptorBlockColor = ds.defaultCaptorBlockColor;
		cs.values.currentDropAreaColor = ds.defaultDropAreaColor;
		cs.values.currentHighlightingColor = ds.defaultHighlightingColor;
		cs.values.currentCaptorTrueColor = ds.defaultCaptorTrueColor;
		cs.values.currentCaptorFalseColor = ds.defaultCaptorFalseColor; 
		cs.values.currentWrongAssociationColor = ds.defaultWrongAssociationColor;

		SaveParameters();
		SyncSettingsUI(); // synchronise les menus des settings avec les bons paramètres
		ApplySettings(); // applique les paramètres à tout le jeu
	}

	public void HookListener(string key)
	{
		flexibleColorPicker.onColorChange.RemoveAllListeners();
		switch (key)
		{
			case "TextColorNormal":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentNormalColor_Text = c;
					SyncColor(f_allTexts, SyncColor_Text);
					SyncLocalization.instance.SyncLocale();
				});
				break;
			case "TextColorSelected":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentSelectedColor_Text = c;
					SyncColor(f_allTexts, SyncColor_Text);
					SyncLocalization.instance.SyncLocale();
				});
				break;
			case "PlaceholderColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentPlaceholderColor = c;
					SyncColor(f_inputfield, Sync_Inputfield);
				});
				break;
			case "DropdownColorNormal":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentNormalColor_Dropdown = c;
					SyncColor(f_dropdown, SyncColor_Dropdown);
				});
				break;
			case "InputfieldColorNormal":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentNormalColor_Inputfield = c;
					SyncColor(f_inputfield, Sync_Inputfield);
				});
				break;
			case "InputfieldColorSelected":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentSelectedColor_Inputfield = c;
					SyncColor(f_inputfield, Sync_Inputfield);
				});
				break;
			case "InputfieldColorSelection":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentSelectionColor_Inputfield = c;
					SyncColor(f_inputfield, Sync_Inputfield);
				});
				break;
			case "InputfieldColorCaret":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentCaretColor_Inputfield = c;
					SyncColor(f_inputfield, Sync_Inputfield);
				});
				break;
			case "ButtonColorNormal":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentNormalColor_Button = c;
					SyncColor(f_buttons, SyncNormalColor, cs.values.currentNormalColor_Button);
				});
				break;
			case "HighlightedColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentHighlightedColor = c;
					SyncColor(f_selectable, SyncHighlightedColor);
					SyncColor(f_inputfield, SyncHighlightedColor);
				});
				break;
			case "PressedColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentPressedColor = c;
					SyncColor(f_selectable, SyncPressedColor);
					SyncColor(f_inputfield, SyncPressedColor);
				});
				break;
			case "SelectedColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentSelectedColor = c;
					SyncColor(f_selectable, SyncSelectedColor);
					SyncColor(f_SyncSelectedColor, SyncGraphicColor, cs.values.currentSelectedColor);
				});
				break;
			case "DisabledColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentDisabledColor = c;
					SyncColor(f_allTexts, SyncColor_Text);
					SyncColor(f_selectable, SyncDisabledColor);
					SyncColor(f_inputfield, SyncDisabledColor);
				});
				break;
			case "IconColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentColor_Icon = c;
					SyncColor(f_icons, SyncIconColor, cs.values.currentColor_Icon);
				});
				break;
			case "Panel1Color":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentColor_Panel1 = c;
					SyncColor(f_panels1, SyncColor_Panel);
				});
				break;
			case "Panel2Color":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentColor_Panel2 = c;
					SyncColor(f_panels2, SyncGraphicColor, cs.values.currentColor_Panel2);
				});
				break;
			case "Panel3Color":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentColor_Panel3 = c;
					SyncColor(f_panels3, SyncGraphicColor, cs.values.currentColor_Panel3);
				});
				break;
			case "PanelColorTexture":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentColor_PanelTexture = c;
					SyncColor(f_panels1, SyncColor_Panel);
				});
				break;
			case "BorderColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentColor_Border = c;
					SyncColor(f_borders, SyncBorderProperties, cs.values.currentColor_Border);
				});
				break;
			case "ScrollbarColorNormal":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentNormalColor_Scrollbar = c;
					SyncColor(f_scrollbar, SyncNormalColor, cs.values.currentNormalColor_Scrollbar);
				});
				break;
			case "ScrollbarColorBackground":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentBackgroundColor_Scrollbar = c;
					SyncColor(f_scrollbar, SyncGraphicColor, cs.values.currentBackgroundColor_Scrollbar);
				});
				break;
			case "ScrollviewColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentBackgroundColor_Scrollview = c;
					SyncColor(f_scrollview, SyncGraphicColor, cs.values.currentBackgroundColor_Scrollview);
				});
				break;
			case "ToggleColorNormal":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentNormalColor_Toggle = c;
					SyncColor(f_toggle, SyncNormalColor, cs.values.currentNormalColor_Toggle);
				});
				break;
			case "TooltipColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentColor_Tooltip = c;
					SyncColor(f_tooltip, SyncGraphicColor, cs.values.currentColor_Tooltip);
				});
				break;
			case "PlayColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentPlayButtonColor = c;
					SyncColor(f_buttonsPlay, SyncNormalColor, cs.values.currentPlayButtonColor);
				});
				break;
			case "PauseColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentPauseButtonColor = c;
					SyncColor(f_buttonsPause, SyncNormalColor, cs.values.currentPauseButtonColor);
				});
				break;
			case "StopColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentStopButtonColor = c;
					SyncColor(f_buttonsStop, SyncNormalColor, cs.values.currentStopButtonColor);
				});
				break;
			case "ActionBlockColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentActionBlockColor = c;
					SyncColor(f_blocks, SyncBlockColor);
				});
				break;
			case "ControlBlockColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentControlBlockColor = c;
					SyncColor(f_blocks, SyncBlockColor);
				});
				break;
			case "OperatorBlockColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentOperatorBlockColor = c;
					SyncColor(f_blocks, SyncBlockColor);
				});
				break;
			case "CaptorBlockColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentCaptorBlockColor = c;
					SyncColor(f_blocks, SyncBlockColor);
				});
				break;
			case "DropAreaColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentDropAreaColor = c;
					SyncColor(f_dropArea, SyncDropAreaColor);
				});
				break; 
			case "HighlightingColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentHighlightingColor = c;
					SyncColor(f_highlightable, SetHighlightingColor);
					SyncColor(f_tileSelection, SyncTileColor);
				});
				break;
			case "CaptorTrueColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentCaptorTrueColor = c;
					SyncColor(f_conditionNotif, SyncConditionNotif);
				});
				break; 
			case "CaptorFalseColor":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentCaptorFalseColor = c;
					SyncColor(f_conditionNotif, SyncConditionNotif);
				});
				break;
			case "WrongAssociation":
				flexibleColorPicker.onColorChange.AddListener(delegate (Color c) {
					cs.values.currentWrongAssociationColor = c;
					if (MainLoop.instance.gameObject.GetComponent<CheckLinkName>() == null)
						GameObjectManager.addComponent<CheckLinkName>(MainLoop.instance.gameObject);
				});
				break;
		}
	}

	private void SyncColor(Family family, Action<GameObject, Color?> call, Color? color = null)
	{
		foreach (GameObject text in family)
		{
			call(text, color);
		}
	}

	public void SetSkillsRepository(int value)
	{
		cs.values.currentSkillsRepository = value;
    }

    public void SetQualitySetting(int value)
	{

        Debug.Log("Setting quality level to: " + value);

        QualitySettings.SetQualityLevel(value);
		cs.values.currentQuality = value;
	}

	public void SetAutoHideTooltip(int value)
	{
		cs.values.currentAutoHideTooltip = value;
	}

	public void IncreaseUISize()
	{
		cs.values.currentUIScale += 0.25f;
		SyncCanvasScaler();
		ds.UIScale.text = cs.values.currentUIScale + "";
	}
	public void DecreaseUISize()
	{
		if (cs.values.currentUIScale >= 0.5f)
			cs.values.currentUIScale -= 0.25f;
		SyncCanvasScaler();
		ds.UIScale.text = cs.values.currentUIScale + "";
	}
	
	public void SyncCanvasScaler()
    {
        foreach (GameObject scalerGo in f_canvasScaler)
			scalerGo.GetComponent<CanvasScaler>().scaleFactor = cs.values.currentUIScale;
        UpdateSafeArea();
    }

	public void SetWallTransparency(int value)
	{
		if (ObstableTransparencySystem.instance != null)
			ObstableTransparencySystem.instance.Pause = value == 0;
		cs.values.currentWallTransparency = value;
	}

	public void SetCameraTracking(int value)
	{
		cs.values.currentCameraTracking = value;
	}

	public void SetGameView(int value)
	{
		if (CameraSystem.instance != null)
			CameraSystem.instance.SetOrthographicView(value == 1);
		cs.values.currentGameView = value;
	}

	public void SetAnimation(int value)
    {
        cs.values.currentAnimation = value;
        // (Dés)Activer les animations des panneaux UI
        foreach (GameObject go in f_animations)
			ApplyAnimation(go);
	}

	private void ApplyAnimation(GameObject go)
	{
		// s'assurer qu'on est bien sur une animation d'UI
		if (go.GetComponentInParent<Canvas>(true) != null)
        {
			Animation anim = go.GetComponent<Animation>();
			if (cs.values.currentAnimation == 1 && !anim.isPlaying)
                anim.Play();
			if (cs.values.currentAnimation == 0 && anim.isPlaying)
                anim.Stop();
            anim.enabled = cs.values.currentAnimation == 1;
            // si on désactive les animations, s'assurer que l'alpha des CanvasGroup est bien visible
            if (go.GetComponent<CanvasGroup>() && cs.values.currentAnimation == 0)
                go.GetComponent<CanvasGroup>().alpha = 1;
        }
	}

	public void SetTooltipView(int value)
	{
		cs.values.currentTooltipView = value;
	}

	public void SyncFonts(int value)
	{
		cs.values.currentFont = value;
		foreach (GameObject go in f_modifiableFonts)
			SyncFont(go);
	}

	private void SyncFont(GameObject go)
	{
		TMP_InputField inputField = go.GetComponent<TMP_InputField>();
		if (inputField != null)
			inputField.fontAsset = ds.fonts[cs.values.currentFont];
		else
			go.GetComponent<TextMeshProUGUI>().font = ds.fonts[cs.values.currentFont];
	}

	// Fonction utilisée pour définir la font dans la liste déroulante de sélection de la font dans les paramètres
	private void FixFont(GameObject go)
	{
		TextMeshProUGUI option = go.GetComponent<TextMeshProUGUI>();
		switch (option.text)
		{
			case "Arial": option.font = ds.fonts[0];
				break;
			case "Comic Sans MS":
				option.font = ds.fonts[1];
				break;
			case "Liberation Sans SDF":
				option.font = ds.fonts[2];
				break;
			case "Luciole":
				option.font = ds.fonts[3];
				break;
			case "Open Dyslexic":
				option.font = ds.fonts[4];
				break;
			case "Orbitron":
				option.font = ds.fonts[5];
				break;
			case "Roboto":
				option.font = ds.fonts[6];
				break;
			case "Tahoma":
				option.font = ds.fonts[7];
				break;
			case "Verdana":
				option.font = ds.fonts[8];
				break;
		}
	}

	private void SetCaretWidth(int value)
    {
        value = Mathf.Clamp(value, 1, 10);
        cs.values.currentCaretWidth = value;
        foreach (GameObject inputGO in f_inputfield)
            Sync_Inputfield(inputGO);
        // être sûr que l'input field est bien synchro
        settingsContent.Find("SectionText/GridContainer/Grid/CaretWidth").GetComponentInChildren<TMP_InputField>().text = value.ToString();
    }

	public void SetCaretWidth(string value)
	{
        if (int.TryParse(value, out int iValue))
            SetCaretWidth(iValue);
        else
            // si problème de parsing, on met la valeur par défaut
            SetCaretWidth(ds.defaultCaretWidth);
    }

	private void SetCaretHeight(float value)
    {
        value = Mathf.Clamp(value, 1, 2);
        cs.values.currentCaretHeight = value;
		foreach (GameObject caretGO in f_inputfieldCaret)
			Sync_CaretHeight(caretGO);
        // être sûr que l'input field est bien synchro
        settingsContent.Find("SectionText/GridContainer/Grid/CaretHeight").GetComponentInChildren<TMP_InputField>().text = value.ToString();
    }

    public void SetCaretHeight(string value)
    {
        if (float.TryParse(value, out float fValue))
            SetCaretHeight(fValue);
        else
            // si problème de parsing, on met la valeur par défaut
            SetCaretHeight(ds.defaultCaretHeight);
    }

    private void SyncColor_Text(GameObject text, Color? unused = null)
	{
		Selectable textSel = text.GetComponent<Selectable>();

		// Ne rien faire si le texte à traiter est le logs des chargements de fichier
		if (LoadingLogs != null && textSel == LoadingLogs)
			return;

		// Pour tous les textes Selectable dont la cible est le texte lui même => Mettre à jour les couleurs du selectable
		if (textSel != null && textSel.targetGraphic == text.GetComponent<Graphic>())
		{
			// forcer la couleur du texte à blanc pour être sûr que la couleur du selectable soit bien celle prise en compte
			SyncGraphicColor(text, Color.white);
			// définir les couleurs du selectable
			ColorBlock currentColor = textSel.colors;
			currentColor.normalColor = cs.values.currentNormalColor_Text;
			currentColor.highlightedColor = cs.values.currentNormalColor_Text;
			currentColor.pressedColor = cs.values.currentNormalColor_Text;
			currentColor.selectedColor = cs.values.currentSelectedColor_Text;
			currentColor.disabledColor = cs.values.currentDisabledColor;
			textSel.colors = currentColor;

		}
		// Pour les textes qui sont enfant d'un LangOption => Mettre à jour la couleur du bouton et le LangOption
		else if (text.GetComponentInParent<LangOption>(true))
		{
			Button langBtn = text.GetComponentInParent<Button>(true);
			ColorBlock currentColor = langBtn.colors;
			currentColor.normalColor = cs.values.currentNormalColor_Text;
			langBtn.colors = currentColor;
			LangOption langOpt = text.GetComponentInParent<LangOption>(true);
			langOpt.on = cs.values.currentSelectedColor_Text;
			langOpt.off = cs.values.currentNormalColor_Text;
		}
		else
		{
			Selectable parentSel = text.GetComponentInParent<Selectable>(true);
			// Pour les textes qui sont enfant d'un Selectable et dont le Selectable contrôle la couleur du texte => Mettre à jour la couleur du Selectable
			if (parentSel != null && parentSel.targetGraphic == text.GetComponent<Graphic>())
			{
				ColorBlock currentColor = parentSel.colors;
				currentColor.normalColor = cs.values.currentNormalColor_Text;
				parentSel.colors = currentColor;
			}
			// Sinon tous les autres textes, on change simplement leur couleur sauf si on est sur un placeholder d'un input field (pour ce cas voir syncColor_Inputfield)
			else
			{
				TMP_InputField inputField = text.GetComponentInParent<TMP_InputField>(true);
				if (inputField == null || inputField.placeholder != text.GetComponent<Graphic>())
					SyncGraphicColor(text, cs.values.currentNormalColor_Text);
			}
		}
	}

	private void SyncColor_Dropdown(GameObject go, Color? unused = null)
	{
		SyncNormalColor(go, cs.values.currentNormalColor_Dropdown);
        SyncGraphicColor(go.GetComponent<TMP_Dropdown>().template.gameObject, cs.values.currentNormalColor_Dropdown);
	}

	private void Sync_Inputfield(GameObject go, Color? unused = null)
	{
		TMP_InputField input = go.GetComponent<TMP_InputField>();
		ColorBlock currentColor = input.colors;
		currentColor.normalColor = cs.values.currentNormalColor_Inputfield;
		currentColor.selectedColor = cs.values.currentSelectedColor_Inputfield;
		input.colors = currentColor;

		input.placeholder.color = cs.values.currentPlaceholderColor;
		input.selectionColor = cs.values.currentSelectionColor_Inputfield;
		input.caretColor = cs.values.currentCaretColor_Inputfield;
		input.caretWidth = cs.values.currentCaretWidth;
	}

	private void Sync_CaretHeight(GameObject go)
	{
		go.transform.localScale = new Vector3(1f, cs.values.currentCaretHeight, 1f);
	}

	private void SyncNormalColor(GameObject go, Color? color)
	{
		Selectable selectable = go.GetComponent<Selectable>();
		if (selectable != null)
		{
			ColorBlock currentColor = selectable.colors;
			currentColor.normalColor = color ?? Color.magenta;
			selectable.colors = currentColor;
        }
        else
            SyncGraphicColor(go, color);
    }

	private void SyncHighlightedColor(GameObject go, Color? unused = null)
	{
		Selectable select = go.GetComponent<Selectable>();
		ColorBlock currentColor = select.colors;
		currentColor.highlightedColor = cs.values.currentHighlightedColor;
		select.colors = currentColor;
	}

	private void SyncPressedColor(GameObject go, Color? unused = null)
	{
		Selectable select = go.GetComponent<Selectable>();
		ColorBlock currentColor = select.colors;
		currentColor.pressedColor = cs.values.currentPressedColor;
		select.colors = currentColor;
	}

	private void SyncSelectedColor(GameObject go, Color? unused = null)
	{
		Selectable select = go.GetComponent<Selectable>();
		ColorBlock currentColor = select.colors;
		currentColor.selectedColor = cs.values.currentSelectedColor;
		select.colors = currentColor;
	}

	private void SyncDisabledColor(GameObject go, Color? unused = null)
	{
		Selectable select = go.GetComponent<Selectable>();
		ColorBlock currentColor = select.colors;
		currentColor.disabledColor = cs.values.currentDisabledColor;
		select.colors = currentColor;
	}

	private void SyncColor_Panel(GameObject go, Color? unused = null)
	{
		SyncGraphicColor(go, cs.values.currentColor_Panel1);
		Transform texture = go.transform.Find("Texture");
		if (texture != null)
			SyncGraphicColor(texture.gameObject, cs.values.currentColor_PanelTexture);
	}

	private void SetBorderThickness(float value)
    {
        value = Mathf.Clamp(value, 1, 10);
        cs.values.currentBorderThickness = value;
        SyncColor(f_borders, SyncBorderProperties);
        // être sûr que l'input field est bien synchro
		settingsContent.Find("SectionColor/GridContainer/Grid/ThicknessBorder").GetComponentInChildren<TMP_InputField>().text = cs.values.currentBorderThickness.ToString();
    }

    public void SetBorderThickness(string value)
    {
        if (float.TryParse(value, out float fValue))
            SetBorderThickness(fValue);
        else
            // si problème de parsing, on met la valeur par défaut
            SetBorderThickness(ds.defaultBorderThickness);
    }

	private void SyncBorderProperties(GameObject go, Color? unused = null)
	{
		SyncGraphicColor(go, cs.values.currentColor_Border);
		go.GetComponent<Image>().pixelsPerUnitMultiplier = 1f / cs.values.currentBorderThickness;
	}

	private void SyncGraphicColor(GameObject go, Color? color)
	{
		go.GetComponent<Graphic>().color = color ?? Color.magenta;
	}

	private void SyncIconColor(GameObject go, Color? color)
	{
		if (go.GetComponent<Selectable>() != null)
			SyncNormalColor(go, color);
		else
			SyncGraphicColor(go, color);
	}

	private void SetSpacing (float value, ref float settingsValue, string hierarchyPath)
	{
		if (settingsValue != value)
		{
			value = Mathf.Clamp(value, -2, 3);
            settingsValue = value;
			foreach (GameObject go in f_allTexts)
				SyncSpacing_Text(go);
            // être sûr que l'input field est bien synchro
            settingsContent.Find(hierarchyPath).GetComponentInChildren<TMP_InputField>().text = settingsValue.ToString();
        }
    }

	private void SetCharSpacing(float value)
	{
		SetSpacing(value, ref cs.values.currentCharSpacing, "SectionText/GridContainer/Grid/CharSpacing");
    }

	public void SetCharSpacing(string value)
	{
        if (float.TryParse(value, out float fValue))
			SetCharSpacing(fValue);
        else
            // si problème de parsing, on met la valeur par défaut
            SetCharSpacing(ds.defaultCharSpacing);
    }

	private void SetWordSpacing(float value)
	{
        SetSpacing(value, ref cs.values.currentWordSpacing, "SectionText/GridContainer/Grid/WordSpacing");
    }

    public void SetWordSpacing(string value)
    {
        if (float.TryParse(value, out float fValue))
			SetWordSpacing(fValue);
        else
            // si problème de parsing, on met la valeur par défaut
            SetWordSpacing(ds.defaultWordSpacing);
    }

    private void SetLineSpacing(float value)
    {
        SetSpacing(value, ref cs.values.currentLineSpacing, "SectionText/GridContainer/Grid/LineSpacing");
    }

    public void SetLineSpacing(string value)
    {
        if (float.TryParse(value, out float fValue))
            SetLineSpacing(fValue);
        else
            // si problème de parsing, on met la valeur par défaut
            SetLineSpacing(ds.defaultLineSpacing);
    }

    private void SetParagraphSpacing(float value)
    {
        SetSpacing(value, ref cs.values.currentParagraphSpacing, "SectionText/GridContainer/Grid/ParagraphSpacing");
    }

    public void SetParagraphSpacing(string value)
    {
        if (float.TryParse(value, out float fValue))
            SetParagraphSpacing(fValue);
        else
            // si problème de parsing, on met la valeur par défaut
            SetParagraphSpacing(ds.defaultParagraphSpacing);
    }

	public void SetDoubleClickDelay(string value)
	{
		if (float.TryParse(value, out float fValue))
		{
			if (fValue < 0)
				fValue = 0;
			cs.values.currentDoubleClickDelay = fValue;
		}
		else
			// si problème de parsing, on met la valeur par défaut
			cs.values.currentDoubleClickDelay = ds.defaultDoubleClickDelay;
		// On informe l'InputSystem avec la valeur déterminée
        InputSystem.settings.multiTapDelayTime = cs.values.currentDoubleClickDelay;
        // être sûr que l'input field est bien synchro au cas où on l'aurait surchargé ici
        settingsContent.Find("SectionInteraction/GridContainer/Grid/DoubleClickDelay").GetComponentInChildren<TMP_InputField>().text = cs.values.currentDoubleClickDelay.ToString();
    }

    public void SetLongClickDelay(string value)
    {
        if (float.TryParse(value, out float fValue))
        {
            if (fValue < 0)
                fValue = 0;
            cs.values.currentLongClickDelay = fValue;
        }
        else
            // si problème de parsing, on met la valeur par défaut
            cs.values.currentLongClickDelay = ds.defaultLongClickDelay;
        // On informe l'InputSystem avec la valeur déterminée
        InputSystem.settings.defaultHoldTime = cs.values.currentLongClickDelay;
        // être sûr que l'input field est bien synchro au cas où on l'aurait surchargé ici
        settingsContent.Find("SectionInteraction/GridContainer/Grid/LongClickDelay").GetComponentInChildren<TMP_InputField>().text = cs.values.currentLongClickDelay.ToString();
    }

    public void SetAutoClick(int value)
    {
		cs.values.currentAutoClick = value;
		// Si on active l'autoClick on passe automatiquement le longClickDelay à 0 pour que l'on puisse éditer les programmes, sinon on le remet à sa valeur par défaut
		if (value == 0)
			SetLongClickDelay(ds.defaultLongClickDelay.ToString());
		else
			SetLongClickDelay("0");
		AutoClickSystem.instance.Pause = value == 0;
    }

    public void SetAutoClickDelay(string value)
    {
        if (float.TryParse(value, out float fValue))
        {
            if (fValue < 0)
                fValue = 0;
            cs.values.currentAutoClickDelay = fValue;
        }
        else
            // si problème de parsing, on met la valeur par défaut
            cs.values.currentAutoClickDelay = ds.defaultAutoClickDelay;
        // être sûr que l'input field est bien synchro au cas où on l'aurait surchargé ici
        settingsContent.Find("SectionInteraction/GridContainer/Grid/AutoClickDelay").GetComponentInChildren<TMP_InputField>().text = cs.values.currentAutoClickDelay.ToString();
    }

    private void SyncSpacing_Text(GameObject textGO)
	{
		TextMeshProUGUI text = textGO.GetComponent<TextMeshProUGUI>();
		// Transformation des numéro d'item sélectionné en valeurs d'espacement
		text.characterSpacing = cs.values.currentCharSpacing * 10;
		text.wordSpacing = cs.values.currentWordSpacing * 10;
		text.lineSpacing = cs.values.currentLineSpacing * 10;
		text.paragraphSpacing = cs.values.currentParagraphSpacing * 10;
	}
	
	private void SyncBlockColor(GameObject go, Color? unused = null)
	{
		switch (go.tag)
		{
			case "UI_Action":
				SyncNormalColor(go, cs.values.currentActionBlockColor);
				break;
			case "UI_Control":
				SyncNormalColor(go, cs.values.currentControlBlockColor);
				break;
			case "UI_Operator":
				SyncNormalColor(go, cs.values.currentOperatorBlockColor);
				break;
			case "UI_Captor":
				SyncNormalColor(go, cs.values.currentCaptorBlockColor);
				break;
		}
	}

	private void SyncDropAreaColor(GameObject go, Color? unused = null)
	{
		if (go.GetComponent<DropZone>())
			SyncGraphicColor(go.transform.Find("PositionBar").gameObject, cs.values.currentDropAreaColor);
        else
			go.GetComponentInChildren<Outline>().effectColor = cs.values.currentDropAreaColor;
	}

	private void SetHighlightingColor(GameObject go, Color? unused = null)
	{
		if (go.GetComponent<Highlightable>())
		{
			go.GetComponent<Highlightable>().highlightedColor = cs.values.currentHighlightingColor;
			if (go.CompareTag("Player") || go.CompareTag("Drone"))
			{
				go.transform.Find("HaloSelection").GetComponent<Renderer>().material.color = cs.values.currentHighlightingColor;
				go.transform.Find("HaloSelection/ArrowPivot/Arrow").GetComponent<Renderer>().material.color = cs.values.currentHighlightingColor;
			}
		}
		else
			go.GetComponent<BasicAction>().highlightedColor = cs.values.currentHighlightingColor;
	}

	private void SyncTileColor(GameObject go, Color? unused = null)
	{
		go.GetComponent<SpriteRenderer>().color = new Color(cs.values.currentHighlightingColor.r, cs.values.currentHighlightingColor.g, cs.values.currentHighlightingColor.b, cs.values.currentHighlightingColor.a * 0.6f);
	}

	private void SyncConditionNotif(GameObject go, Color? unused = null)
	{
		if (go.name == "true" || go.name == "Unlocked")
			SyncGraphicColor(go, cs.values.currentCaptorTrueColor);
		else
			SyncGraphicColor(go, cs.values.currentCaptorFalseColor);
	}

	// See avatar selector in ConnexionScene and TitleScreen
	public void SelectAvatar(Image src)
    {
		foreach (GameObject go in f_avatarTarget)
			go.GetComponent<Image>().sprite = src.sprite;
		userData.avatarSelected = src.transform.parent.GetSiblingIndex();
	}

	// see InputField in MiddleSetYear un ConnexionScene
	public void SetBirthYear(string year)
    {
		userData.birthYear = year;
    }

	// see Toggle in MiddleSetYear un ConnexionScene
	public void SetIsTeacher(bool state)
	{
		userData.isTeacher = state;
	}
}
