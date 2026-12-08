using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace KazistovVvUI
{
    /// <summary>
    /// ВИРТУАЛЬНЫЙ ГЕЙМПАД (ЭТАП 9): мини-индикатор на экране, который показывает
    /// ТЕКУЩИЕ НАЖАТИЯ — какой стик отклонён, какие кнопки нажаты, насколько выжаты
    /// триггеры. Нужен потому, что оператор взял геймпад впервые: видно, что система
    /// действительно видит нажатие, и не нужно угадывать раскладку.
    ///
    /// Панель живёт в левом нижнем углу (над статус-баром), скрывается настройкой
    /// «Виртуальный геймпад» (вкладка «Интерфейс»). Когда геймпад не подключён,
    /// показывается одна строка «Нет геймпада» — управление при этом не активируется.
    /// </summary>
    public class KvGamepadHud : MonoBehaviour
    {
        private const float PanelWidth = 316f;
        private const float PanelHeight = 104f;

        private RectTransform root;
        private Image bg;
        private Text title;
        private Text lastAction;
        private Image leftDot;
        private Image rightDot;
        private Image leftTriggerFill;
        private Image rightTriggerFill;
        private readonly Dictionary<string, Image> pills = new Dictionary<string, Image>();

        /// <summary>§36 (C3): тексты «таблеток» и их действия — чтобы менять надписи под раскладку.</summary>
        private readonly Dictionary<string, Text> pillTexts = new Dictionary<string, Text>();
        private readonly Dictionary<string, string> pillActions = new Dictionary<string, string>();

        /// <summary>§36 (C3): последний собранный индикатор (для смены раскладки без пересборки).</summary>
        public static KvGamepadHud Instance { get; private set; }

        /// <summary>§36 (C3): перерисовать надписи кнопок под текущую раскладку геймпада.</summary>
        public void ApplyLayout()
        {
            foreach (KeyValuePair<string, Text> pair in pillTexts)
            {
                if (pair.Value == null) continue;
                string action;
                pillActions.TryGetValue(pair.Key, out action);
                pair.Value.text = KvGamepadLayouts.KeyLabel(pair.Key) + " · " + (action ?? "");
            }
        }

        /// <summary>§36 (C3): надпись «таблетки» для проверок (какая раскладка сейчас на экране).</summary>
        public string PillLabel(string key)
        {
            Text t;
            return pillTexts.TryGetValue(key, out t) && t != null ? t.text : "";
        }

        /// <summary>
        /// ИНТЕРВАЛ ОБНОВЛЕНИЯ ИНДИКАТОРА, СЕКУНД (оптимизация MR, 17.11.2026).
        /// Общая функция <see cref="KazistovVvFeatures.KvMrPerformance"/>: в MR обновления идут
        /// реже, чем в VR, — и в том, и в другом случае по таймеру, а не каждый кадр.
        /// ВОССТАНОВЛЕНО 08.12 (мутация волны снесла член — охраняется KvMrOptimizationTests).
        /// </summary>
        public float UpdateInterval
        {
            get { return KazistovVvFeatures.KvMrPerformance.UiUpdateIntervalSeconds(); }
        }

        /// <summary>Когда последний раз обновлялись строки (таймер <see cref="UpdateInterval"/>).</summary>
        private float lastTick = -1000f;

        /// <summary>Панель видна (диагностика).</summary>
        public bool Visible { get { return root != null && root.gameObject.activeSelf; } }
        /// <summary>Сколько «кнопок-таблеток» на индикаторе (диагностика).</summary>
        public int PillCount { get { return pills.Count; } }
        /// <summary>Подпись состояния геймпада (диагностика).</summary>
        public string StatusText { get { return title != null ? title.text : ""; } }

        /// <summary>Собрать индикатор на канвасе.</summary>
        public static KvGamepadHud Create(RectTransform canvas)
        {
            GameObject go = new GameObject("KvGamepadHud", typeof(RectTransform));
            go.transform.SetParent(canvas, false);
            RectTransform rt = (RectTransform)go.transform;
            KvTheme.Stretch(rt);
            KvGamepadHud hud = go.AddComponent<KvGamepadHud>();
            hud.canvasRect = canvas;
            hud.Build();
            Instance = hud;
            return hud;
        }

        private RectTransform canvasRect;

        private void Build()
        {
            GameObject panelGo = new GameObject("Panel", typeof(Image));
            panelGo.transform.SetParent(transform, false);
            root = (RectTransform)panelGo.transform;
            root.anchorMin = new Vector2(0f, 0f);
            root.anchorMax = new Vector2(0f, 0f);
            root.pivot = new Vector2(0f, 0f);
            root.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            root.anchoredPosition = new Vector2(10f, KvStatusBar.Height + 24f);
            bg = panelGo.GetComponent<Image>();
            bg.sprite = KvTheme.WhiteSprite;
            bg.color = new Color(KvTheme.PanelBg.r, KvTheme.PanelBg.g, KvTheme.PanelBg.b, 0.88f);
            bg.raycastTarget = false;
            Outline o = panelGo.AddComponent<Outline>();
            o.effectColor = KvTheme.Border;
            o.effectDistance = new Vector2(1f, -1f);
            o.useGraphicAlpha = false;

            title = KvTheme.CreateText(root, "Title", "", KvTheme.FontSizeSmall - 1,
                TextAnchor.MiddleLeft, KvTheme.TextDim);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0f, 1f);
            title.rectTransform.sizeDelta = new Vector2(-10f, 14f);
            title.rectTransform.anchoredPosition = new Vector2(5f, -3f);

            // --- два стика
            leftDot = Stick("Left", 5f, -20f);
            rightDot = Stick("Right", 40f, -20f);

            // --- триггеры (полоски, заполняются по выжатию)
            leftTriggerFill = Trigger("LT", 5f, -52f);
            rightTriggerFill = Trigger("RT", 5f, -64f);

            // --- кнопки-таблетки
            // §30 (ЗАДАЧА 8): подписи приведены к УТВЕРЖДЁННОЙ раскладке. Они читаются
            // рядом с нажатием, поэтому пишем коротко и по делу: что кнопка ДЕЛАЕТ.
            float x = 76f;
            float y = -19f;
            string[,] layout =
            {
                { "Y", "лазер зел." }, { "X", "лазер красн." }, { "B", "отмена / ПКМ" }, { "A", "да / ЛКМ" },
                { "LB", "СТОП" }, { "RB", "режим точки" },
                // §32 (C1): короткое Options — переключение режима (Tab), долгое — палитра команд.
                { "Options", "режим (Tab)" }, { "Options", "долго — палитра" },
                // §33 (A4): короткое Select — окно F12, долгое — скриншот (как F8).
                { "Select", "F12 / долго — F8" },
                { "DUp", "глубже (долго — меню)" }, { "DDown", "ближе" },
                { "DLeft", "робот" }, { "DRight", "робот" },
                { "L3", "бег / ускор. курсора" }, { "R3", "взгляд вперёд" }
            };
            for (int i = 0; i < layout.GetLength(0); i++)
            {
                string key = layout[i, 0];
                string caption = layout[i, 1];
                AddPill(key, caption, x, y);
                x += 78f;
                if (x > PanelWidth - 80f)
                {
                    x = 76f;
                    y -= 16f;
                }
            }

            lastAction = KvTheme.CreateText(root, "Action", "", KvTheme.FontSizeSmall - 1,
                TextAnchor.MiddleLeft, KvTheme.Accent);
            lastAction.rectTransform.anchorMin = new Vector2(0f, 0f);
            lastAction.rectTransform.anchorMax = new Vector2(1f, 0f);
            lastAction.rectTransform.pivot = new Vector2(0f, 0f);
            lastAction.rectTransform.sizeDelta = new Vector2(-10f, 13f);
            lastAction.rectTransform.anchoredPosition = new Vector2(5f, 3f);

            root.sizeDelta = new Vector2(PanelWidth, PanelHeight);
            root.gameObject.SetActive(KvSettings.GamepadHud);

            // §36 (C3): надписи кнопок строятся сразу под ТЕКУЩУЮ раскладку.
            // Подписки на смену раскладки и темы — с защитой от двойной подписки при пересборке.
            KvGamepadLayouts.Changed -= ApplyLayout;
            KvGamepadLayouts.Changed += ApplyLayout;
            ApplyLayout();

            // Подпись состояния заполняется СРАЗУ (а не только в Update): индикатор не должен
            // показывать пустую строку ни одного кадра — в том числе в первом кадре после сборки.
            RefreshStatus();
        }

        /// <summary>Обновить строку состояния («ГЕЙМПАД: …» / «НЕТ ГЕЙМПАДА»).</summary>
        private void RefreshStatus()
        {
            if (title == null) return;
            KvGamepadRouter router = KvGamepadRouter.Instance;
            bool present = router != null && router.Present;
            string text = present
                ? KvLoc.T("gamepad.connected", "ГЕЙМПАД") + ": " + router.DeviceName
                : KvLoc.T("gamepad.absent", "НЕТ ГЕЙМПАДА — управление геймпадом не активно");
            // §32 (C1): ПОДСКАЗКА О РЕЖИМЕ UI ОТЛОЖЕНА. Инъекция курсора геймпадом (стик —
            // курсор, D-Pad — шаг, A/RT — ЛКМ, B/LT — ПКМ) в эту ветку не перенесена: она живёт
            // в снимке-ревью (KvGamepadRouter §32 C1). Вернуть строку вместе с переносом инъекции —
            // иначе подсказка обещает управление, которого в сборке нет (ЖУРНАЛ_КОСЯКОВ 08.12).
            title.text = text;
        }

        private Image Stick(string name, float x, float y)
        {
            GameObject circleGo = new GameObject("Stick_" + name, typeof(Image));
            circleGo.transform.SetParent(root, false);
            Image circle = circleGo.GetComponent<Image>();
            circle.sprite = KvIcons.Get("joint", 26);
            circle.color = KvTheme.TextDisabled;
            circle.raycastTarget = false;
            RectTransform cr = circle.rectTransform;
            cr.anchorMin = cr.anchorMax = new Vector2(0f, 1f);
            cr.pivot = new Vector2(0f, 1f);
            cr.sizeDelta = new Vector2(30f, 30f);
            cr.anchoredPosition = new Vector2(x, y);

            GameObject dotGo = new GameObject("Dot", typeof(Image));
            dotGo.transform.SetParent(circleGo.transform, false);
            Image dot = dotGo.GetComponent<Image>();
            dot.sprite = KvTheme.WhiteSprite;
            dot.color = KvTheme.Accent;
            dot.raycastTarget = false;
            RectTransform dr = dot.rectTransform;
            dr.anchorMin = dr.anchorMax = new Vector2(0.5f, 0.5f);
            dr.pivot = new Vector2(0.5f, 0.5f);
            dr.sizeDelta = new Vector2(8f, 8f);
            dr.anchoredPosition = Vector2.zero;
            return dot;
        }

        private Image Trigger(string label, float x, float y)
        {
            GameObject barGo = new GameObject("Trig_" + label, typeof(Image));
            barGo.transform.SetParent(root, false);
            Image bar = barGo.GetComponent<Image>();
            bar.sprite = KvTheme.WhiteSprite;
            bar.color = KvTheme.ButtonBg;
            bar.raycastTarget = false;
            RectTransform br = bar.rectTransform;
            br.anchorMin = br.anchorMax = new Vector2(0f, 1f);
            br.pivot = new Vector2(0f, 1f);
            br.sizeDelta = new Vector2(66f, 8f);
            br.anchoredPosition = new Vector2(x, y);

            Text t = KvTheme.CreateText(bar.rectTransform, "L", label, KvTheme.FontSizeSmall - 3,
                TextAnchor.MiddleLeft, KvTheme.TextMain);
            KvTheme.Stretch(t.rectTransform, 2f, 2f, 0f, 0f);

            GameObject fillGo = new GameObject("Fill", typeof(Image));
            fillGo.transform.SetParent(barGo.transform, false);
            Image fill = fillGo.GetComponent<Image>();
            fill.sprite = KvTheme.WhiteSprite;
            fill.color = KvTheme.Accent;
            fill.raycastTarget = false;
            RectTransform fr = fill.rectTransform;
            fr.anchorMin = new Vector2(0f, 0f);
            fr.anchorMax = new Vector2(0f, 1f);
            fr.pivot = new Vector2(0f, 0.5f);
            fr.sizeDelta = new Vector2(0f, -2f);
            fr.anchoredPosition = new Vector2(1f, 0f);
            return fill;
        }

        private void AddPill(string key, string caption, float x, float y)
        {
            GameObject go = new GameObject("Pill_" + key, typeof(Image));
            go.transform.SetParent(root, false);
            Image img = go.GetComponent<Image>();
            img.sprite = KvTheme.WhiteSprite;
            img.color = new Color(0f, 0f, 0f, 0f);
            img.raycastTarget = false;
            RectTransform rt = img.rectTransform;
            rt.anchorMin = rt.anchorMax = new Vector2(0f, 1f);
            rt.pivot = new Vector2(0f, 1f);
            rt.sizeDelta = new Vector2(76f, 14f);
            rt.anchoredPosition = new Vector2(x, y);

            // §36 (C3): НАДПИСЬ КНОПКИ ЗАВИСИТ ОТ РАСКЛАДКИ (Xbox / PlayStation / Switch /
            // Steam Deck): действие одно и то же, а имя кнопки у разных пультов разное.
            Text t = KvTheme.CreateText(rt, "Text",
                KvGamepadLayouts.KeyLabel(key) + " · " + caption,
                KvTheme.FontSizeSmall - 3, TextAnchor.MiddleLeft, KvTheme.TextDisabled);
            KvTheme.Stretch(t.rectTransform, 3f, 1f, 0f, 0f);
            pills[key] = img;
            pillTexts[key] = t;
            pillActions[key] = caption;
        }

        private void Update()
        {
            if (root == null) return;
            bool enabled = KvSettings.GamepadHud;
            if (root.gameObject.activeSelf != enabled) root.gameObject.SetActive(enabled);
            if (!enabled) return;

            // ТРОТТЛИНГ (оптимизация MR, 17.11.2026). Ниже — сборка строк состояния и цветов:
            // в `Update` она аллоцирует строки (`+ ": "` в каждой подписи) и гонит их через
            // сборщик мусора каждый кадр (Docs/PERFORMANCE_AUDIT.md, §3.1 «KvGamepadHud.Update —
            // 7 аллокаций»). По таймеру те же строки собираются 20 раз в секунду в VR и ещё
            // реже в MR; индикатор от этого не «замерзает» — показываемое состояние меняется
            // медленнее кадра, а не медленнее действия оператора.
            if (!KazistovVvFeatures.KvMrPerformance.Due(Time.unscaledTime, UpdateInterval, ref lastTick))
                return;

            KvGamepadRouter router = KvGamepadRouter.Instance;
            bool present = router != null && router.Present;

            RefreshStatus();

            if (!present)
            {
                if (leftDot != null) leftDot.color = KvTheme.TextDisabled;
                if (rightDot != null) rightDot.color = KvTheme.TextDisabled;
                if (leftTriggerFill != null) leftTriggerFill.rectTransform.sizeDelta = new Vector2(0f, -2f);
                if (rightTriggerFill != null) rightTriggerFill.rectTransform.sizeDelta = new Vector2(0f, -2f);
                foreach (KeyValuePair<string, Image> pair in pills)
                    pair.Value.color = new Color(0f, 0f, 0f, 0f);
                if (lastAction != null) lastAction.text = "";
                return;
            }

            // --- стики: положение точки внутри круга
            if (leftDot != null)
            {
                leftDot.rectTransform.anchoredPosition = router.LeftStick * 10f;
                leftDot.color = router.LeftStick.sqrMagnitude > 0.001f ? KvTheme.Accent : KvTheme.TextDisabled;
            }
            if (rightDot != null)
            {
                rightDot.rectTransform.anchoredPosition = router.RightStick * 10f;
                rightDot.color = router.RightStick.sqrMagnitude > 0.001f ? KvTheme.Accent : KvTheme.TextDisabled;
            }

            // --- триггеры
            if (leftTriggerFill != null)
                leftTriggerFill.rectTransform.sizeDelta = new Vector2(64f * router.LeftTrigger, -2f);
            if (rightTriggerFill != null)
                rightTriggerFill.rectTransform.sizeDelta = new Vector2(64f * router.RightTrigger, -2f);

            // --- кнопки
            foreach (KeyValuePair<string, Image> pair in pills)
            {
                bool on = router.Pressed.Contains(pair.Key);
                pair.Value.color = on
                    ? new Color(KvTheme.Accent.r, KvTheme.Accent.g, KvTheme.Accent.b, 0.55f)
                    : new Color(0f, 0f, 0f, 0f);
            }

            if (lastAction != null)
                lastAction.text = string.IsNullOrEmpty(router.LastAction)
                    ? "" : KvLoc.T("gamepad.last", "последнее") + ": " + router.LastAction;
        }

        /// <summary>Перекрасить под текущую тему.</summary>
        public void Repaint()
        {
            if (bg != null)
                bg.color = new Color(KvTheme.PanelBg.r, KvTheme.PanelBg.g, KvTheme.PanelBg.b, 0.88f);
            if (title != null) title.color = KvTheme.TextDim;
            if (lastAction != null) lastAction.color = KvTheme.Accent;
        }

        /// <summary>
        /// ПАРНАЯ ОТПИСКА (пул «статические подписки»): `Build()` подписывается на
        /// статическое `KvGamepadLayouts.Changed`, а `Instance` — единственный владелец
        /// индикатора. Без этой пары уничтоженный HUD оставался бы подписчиком события
        /// (утечка при пересборке оболочки), а `Instance` указывал бы на мёртвый объект.
        /// Образец — `KvModeBadge.OnDestroy` / `KvStatusBar.OnDestroy`.
        /// </summary>
        private void OnDestroy()
        {
            KvGamepadLayouts.Changed -= ApplyLayout;
            if (Instance == this) Instance = null;
        }
    }

    /// <summary>
    /// §33 (ЗАДАЧА A3). ОВЕРЛЕЙ РАСКЛАДКИ ПРИ ПОДКЛЮЧЕНИИ ГЕЙМПАДА.
    ///
    /// ЧТО ЗАДАЧА ТРЕБУЕТ И ЧТО СДЕЛАНО:
    ///   • показывается при ПОДКЛЮЧЕНИИ геймпада и живёт 5 секунд (`LifeSeconds`);
    ///   • текст — раскладка: левый стик — движение, правый — обзор; A/RT — подтвердить,
    ///     B/LT — отмена; X/Y — лазеры; D-Pad — глубина/робот; Options — режим UI
    ///     (долго — палитра), Select — F12, скриншот — F8;
    ///   • ОТДЕЛЬНЫЙ КАНВАС `ScreenSpaceOverlay` со своим `sortingOrder = 3`:
    ///     выше оболочки (0) и плашки режима (2), НИЖЕ всех окон (F-панель 45, верстак 46,
    ///     метрики 50 и т. д.) — как и требует ТЗ;
    ///   • `HideFlags.HideInHierarchy` на корне канваса (сцена не засоряется);
    ///   • автоматически скрывается через 5 с ИЛИ по любой кнопке/клавише (после короткой
    ///     паузы 0,35 с — иначе кнопка, которой оператор включил геймпад, скрыла бы подсказку
    ///     в тот же кадр);
    ///   • ПОВТОРНО не показывается, если геймпад в этой сессии уже подключался
    ///     (статический флаг сессии; отдельный флаг в PlayerPrefs для этого НЕ нужен —
    ///     ТЗ допускает «флаг в памяти», а PlayerPrefs заставлял бы новую сессию молчать);
    ///   • кликов НЕ перехватывает: у всех изображений `raycastTarget = false`,
    ///     у `CanvasGroup` выключены `blocksRaycasts`/`interactable`.
    ///
    /// УНИЧТОЖЕНИЕ. Канвас — КОРНЕВОЙ объект (так надо для Overlay-режима), поэтому владелец
    /// обязан его убрать: `Dispose()` зовётся из `KvGamepadRouter.OnDestroy`. Урок §30/§32
    /// («Some objects were not cleaned up when closing the scene») применён сразу.
    /// </summary>
    public class KvGamepadLayoutOverlay : MonoBehaviour
    {
        /// <summary>Сколько секунд показывается подсказка (ТЗ A3: 5).</summary>
        public const float LifeSeconds = 5f;
        /// <summary>Пауза, в течение которой нажатия НЕ скрывают подсказку (с).</summary>
        public const float InputGraceSeconds = 0.35f;
        /// <summary>Слой отображения: выше оболочки (0) и плашки режима (2), ниже окон (45+).</summary>
        public const int SortingOrder = 3;

        private static KvGamepadLayoutOverlay instance;
        private static bool shownThisSession;

        private Canvas canvas;
        private RectTransform root;
        private float timeLeft;
        private float aliveFor;
        private KvGamepadRouter router;

        /// <summary>Подсказка сейчас видна.</summary>
        public bool Visible { get { return root != null && root.gameObject.activeSelf; } }
        /// <summary>Показывалась ли подсказка в этой сессии (для отчёта и диагностики).</summary>
        public static bool ShownThisSession { get { return shownThisSession; } }

        /// <summary>
        /// §33 (A3). Сообщить о подключённом геймпаде. Вызывается КАЖДЫЙ кадр, пока геймпад
        /// подключён (из `KvGamepadRouter.Update`) — сама функция решает, показывать ли подсказку:
        /// только при ПЕРВОМ подключении в сессии.
        /// </summary>
        public static void NotifyConnected(KvGamepadRouter router)
        {
            if (shownThisSession)
            {
                if (instance != null) instance.router = router;
                return;
            }
            shownThisSession = true;
            Ensure();
            if (instance == null) return;
            instance.router = router;
            instance.Show();
        }

        /// <summary>Создать (или вернуть) оверлей. Повторные вызовы ничего не ломают.</summary>
        public static KvGamepadLayoutOverlay Ensure()
        {
            if (instance != null) return instance;
            // Второй экземпляр после перезагрузки сцены не создаём — это утечка (§30/§32).
            KvGamepadLayoutOverlay found =
                UnityEngine.Object.FindAnyObjectByType<KvGamepadLayoutOverlay>();
            if (found != null)
            {
                instance = found;
                return instance;
            }

            GameObject go = new GameObject("KvGamepadLayoutCanvas", typeof(Canvas),
                typeof(CanvasScaler), typeof(UnityEngine.UI.GraphicRaycaster));
            // Корневой объект: Overlay-канвас обязан совпадать с экраном «пиксель в пиксель»,
            // поэтому родителем канвас оболочки ему быть нельзя (см. §30, KvModeBadge).
            go.hideFlags = HideFlags.HideInHierarchy;

            Canvas c = go.GetComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = SortingOrder;

            CanvasScaler scaler = go.GetComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1920f, 1080f);
            scaler.screenMatchMode = CanvasScaler.ScreenMatchMode.MatchWidthOrHeight;
            scaler.matchWidthOrHeight = 0.5f;

            instance = go.AddComponent<KvGamepadLayoutOverlay>();
            instance.canvas = c;
            instance.Build((RectTransform)go.transform);
            return instance;
        }

        private void Build(RectTransform canvasRect)
        {
            GameObject panelGo = new GameObject("Panel", typeof(Image), typeof(CanvasGroup));
            panelGo.transform.SetParent(canvasRect, false);
            root = (RectTransform)panelGo.transform;
            root.anchorMin = root.anchorMax = new Vector2(0.5f, 0.5f);
            root.pivot = new Vector2(0.5f, 0.5f);
            root.sizeDelta = new Vector2(620f, 214f);
            root.anchoredPosition = new Vector2(0f, -110f);

            Image bg = panelGo.GetComponent<Image>();
            bg.sprite = KvTheme.WhiteSprite;
            bg.color = new Color(KvTheme.PanelBg.r, KvTheme.PanelBg.g, KvTheme.PanelBg.b, 0.92f);
            bg.raycastTarget = false;               // подсказка НЕ перехватывает клики

            Outline o = panelGo.AddComponent<Outline>();
            o.effectColor = KvTheme.Border;
            o.effectDistance = new Vector2(1f, -1f);
            o.useGraphicAlpha = false;

            CanvasGroup group = panelGo.GetComponent<CanvasGroup>();
            group.alpha = 1f;
            group.blocksRaycasts = false;           // ни один клик не уходит в подсказку
            group.interactable = false;

            Text title = KvTheme.CreateText(root, "Title", "РАСКЛАДКА ГЕЙМПАДА",
                KvTheme.FontSizeTitle, TextAnchor.MiddleCenter, KvTheme.Accent);
            title.rectTransform.anchorMin = new Vector2(0f, 1f);
            title.rectTransform.anchorMax = new Vector2(1f, 1f);
            title.rectTransform.pivot = new Vector2(0.5f, 1f);
            title.rectTransform.sizeDelta = new Vector2(-16f, 24f);
            title.rectTransform.anchoredPosition = new Vector2(0f, -6f);
            title.raycastTarget = false;

            string[] lines =
            {
                "Левый стик — движение, правый — обзор",
                "A / RT — подтвердить, B / LT — отмена",
                "X / Y — лазеры (красный / зелёный)",
                "D-Pad — глубина шарика и переключение робота",
                "Options — режим UI (долго — палитра команд)",
                "Select — окно горячих клавиш (F12) · скриншот — F8"
            };
            float y = -34f;
            for (int i = 0; i < lines.Length; i++)
            {
                Text t = KvTheme.CreateText(root, "Line" + i, lines[i], KvTheme.FontSizeSmall,
                    TextAnchor.MiddleLeft, KvTheme.TextMain);
                t.rectTransform.anchorMin = new Vector2(0f, 1f);
                t.rectTransform.anchorMax = new Vector2(1f, 1f);
                t.rectTransform.pivot = new Vector2(0.5f, 1f);
                t.rectTransform.sizeDelta = new Vector2(-24f, 18f);
                t.rectTransform.anchoredPosition = new Vector2(0f, y);
                t.raycastTarget = false;
                y -= 19f;
            }

            Text hint = KvTheme.CreateText(root, "Hint",
                "подсказка исчезнет через 5 с или по любой кнопке · окно геймпада: «Сервис → Настройки → Виртуальный геймпад»",
                KvTheme.FontSizeSmall - 1, TextAnchor.MiddleCenter, KvTheme.TextDisabled);
            hint.rectTransform.anchorMin = new Vector2(0f, 0f);
            hint.rectTransform.anchorMax = new Vector2(1f, 0f);
            hint.rectTransform.pivot = new Vector2(0.5f, 0f);
            hint.rectTransform.sizeDelta = new Vector2(-16f, 16f);
            hint.rectTransform.anchoredPosition = new Vector2(0f, 6f);
            hint.raycastTarget = false;

            root.gameObject.SetActive(false);
        }

        /// <summary>Показать подсказку (заново запускает таймер 5 с).</summary>
        public void Show()
        {
            if (root == null) return;
            timeLeft = LifeSeconds;
            aliveFor = 0f;
            root.gameObject.SetActive(true);
            Debug.Log("[KazistovVv] Геймпад: показана подсказка с раскладкой (" +
                      LifeSeconds.ToString("0") + " с, один раз за сессию)");
        }

        /// <summary>Скрыть подсказку.</summary>
        public void Hide()
        {
            if (root != null) root.gameObject.SetActive(false);
        }

        /// <summary>Уничтожить канвас оверлея (вызывается владельцем — роутером геймпада).</summary>
        public static void Dispose()
        {
            if (instance == null)
            {
                KvGamepadLayoutOverlay found =
                    UnityEngine.Object.FindAnyObjectByType<KvGamepadLayoutOverlay>();
                if (found == null) return;
                instance = found;
            }
            if (instance != null && instance.gameObject != null)
            {
                if (Application.isPlaying) Destroy(instance.gameObject);
                else DestroyImmediate(instance.gameObject);
            }
            instance = null;
        }

        /// <summary>Сброс флага сессии (новая сессия PlayMode).</summary>
        public static void ResetSession()
        {
            shownThisSession = false;
        }

        /// <summary>
        /// §33 (A3). Флаг «подсказка уже показывалась» — статический, поэтому его надо снять
        /// на старте НОВОЙ сессии PlayMode (в проекте выключена перезагрузка домена —
        /// ровно та же причина, по которой §32 добавлял такой сброс курсору).
        /// </summary>
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        private static void OnPlaySessionStart()
        {
            shownThisSession = false;
            instance = null;
        }

        private void Update()
        {
            if (root == null || !root.gameObject.activeSelf) return;
            aliveFor += Time.unscaledDeltaTime;
            timeLeft -= Time.unscaledDeltaTime;
            if (timeLeft <= 0f)
            {
                Hide();
                return;
            }
            if (aliveFor < InputGraceSeconds) return;
            if (AnyInput()) Hide();
        }

        /// <summary>«Любая кнопка»: геймпад, клавиатура или мышь.</summary>
        private bool AnyInput()
        {
            if (router != null && router.Pressed.Count > 0) return true;
            try
            {
                UnityEngine.InputSystem.Keyboard k = UnityEngine.InputSystem.Keyboard.current;
                if (k != null && k.anyKey.wasPressedThisFrame) return true;
                UnityEngine.InputSystem.Mouse m = UnityEngine.InputSystem.Mouse.current;
                if (m != null && (m.leftButton.wasPressedThisFrame ||
                                  m.rightButton.wasPressedThisFrame ||
                                  m.middleButton.wasPressedThisFrame)) return true;
            }
            catch (System.Exception)
            {
                // Законный отказ: список устройств геймпада может быть недоступен (драйвер/
                // платформа без InputSystem-устройств). Дальше — запасной опрос клавиатуры.
            }
            try { return Input.anyKeyDown; }
            catch (System.Exception) { return false; }
        }
    }

    /// <summary>§36 (C3). Вариант раскладки геймпада (какой пульт у оператора в руках).</summary>
    public enum KvGamepadLayout
    {
        Xbox = 0,
        PlayStation = 1,
        Switch = 2,
        SteamDeck = 3
    }

    /// <summary>
    /// §36 (ЗАДАЧА C3). РАСКЛАДКИ НА ВЫБОР: Xbox / PlayStation / Switch / Steam Deck.
    ///
    /// Действия кнопок в проекте ОДНИ И ТЕ ЖЕ (они утверждены в §30 и не меняются) —
    /// меняются только НАДПИСИ на индикаторе геймпада, чтобы оператор видел имена кнопок
    /// своего пульта. Выбор хранится в PlayerPrefs и применяется к индикатору сразу.
    /// </summary>
    public static class KvGamepadLayouts
    {
        public const string Key = "KazistovVv.UI.GamepadLayout";

        private static bool loaded;
        private static KvGamepadLayout current = KvGamepadLayout.Xbox;

        /// <summary>Смена раскладки (индикатор перерисовывает надписи).</summary>
        public static event Action Changed;

        public static KvGamepadLayout Current
        {
            get
            {
                Ensure();
                return current;
            }
            set
            {
                Ensure();
                if (current == value) return;
                current = value;
                PlayerPrefs.SetInt(Key, (int)value);
                PlayerPrefs.Save();
                Debug.Log("[§36/C3] раскладка геймпада: " + Label(value));
                if (Changed != null) Changed();
            }
        }

        public static KvGamepadLayout Cycle()
        {
            int next = ((int)Current + 1) % 4;
            Current = (KvGamepadLayout)next;
            return Current;
        }

        public static string Label(KvGamepadLayout layout)
        {
            switch (layout)
            {
                case KvGamepadLayout.PlayStation: return "PlayStation";
                case KvGamepadLayout.Switch: return "Switch";
                case KvGamepadLayout.SteamDeck: return "Steam Deck";
                default: return "Xbox";
            }
        }

        /// <summary>Имя кнопки на конкретном пульте (ключ — «A», «LB», «Options», «L3»…).</summary>
        public static string KeyLabel(string key)
        {
            return KeyLabel(key, Current);
        }

        public static string KeyLabel(string key, KvGamepadLayout layout)
        {
            if (string.IsNullOrEmpty(key)) return "";
            switch (layout)
            {
                case KvGamepadLayout.PlayStation:
                    switch (key)
                    {
                        case "A": return "✕";
                        case "B": return "○";
                        case "X": return "□";
                        case "Y": return "△";
                        case "LB": return "L1";
                        case "RB": return "R1";
                        case "LT": return "L2";
                        case "RT": return "R2";
                        case "Options": return "Options";
                        case "Select": return "Create";
                        default: return key;
                    }
                case KvGamepadLayout.Switch:
                    switch (key)
                    {
                        case "A": return "B";
                        case "B": return "A";
                        case "X": return "Y";
                        case "Y": return "X";
                        case "LB": return "L";
                        case "RB": return "R";
                        case "LT": return "ZL";
                        case "RT": return "ZR";
                        case "Options": return "+";
                        case "Select": return "−";
                        default: return key;
                    }
                case KvGamepadLayout.SteamDeck:
                    switch (key)
                    {
                        case "LB": return "L1";
                        case "RB": return "R1";
                        case "LT": return "L2";
                        case "RT": return "R2";
                        case "Options": return "☰";
                        case "Select": return "⧉";
                        default: return key;
                    }
                default:
                    switch (key)
                    {
                        case "Options": return "Menu";
                        case "Select": return "View";
                        default: return key;
                    }
            }
        }

        /// <summary>Описание раскладки для подсказок и панели настроек.</summary>
        public static string Describe()
        {
            return "раскладка геймпада: " + Label(Current) +
                   " · A/B/X/Y → " + KeyLabel("A", Current) + "/" + KeyLabel("B", Current) + "/" +
                   KeyLabel("X", Current) + "/" + KeyLabel("Y", Current) +
                   " · действия кнопок не меняются (утверждены в §30)";
        }

        private static void Ensure()
        {
            if (loaded) return;
            loaded = true;
            current = (KvGamepadLayout)Mathf.Clamp(PlayerPrefs.GetInt(Key, (int)KvGamepadLayout.Xbox), 0, 3);
        }
    }
}
