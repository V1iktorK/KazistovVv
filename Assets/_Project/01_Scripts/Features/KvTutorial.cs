using System;
using System.Collections.Generic;
using UnityEngine;
using KazistovVvUI;
using TrajectoryCore;

namespace KazistovVvFeatures
{
    /// <summary>
    /// ЭТАП 2 ТЗ: ТУТОРИАЛ / ONBOARDING.
    ///
    /// Четыре шага ровно по ТЗ:
    ///   1. как выбрать точку (красный лазер);
    ///   2. как подтвердить траекторию (зелёный лазер);
    ///   3. как двигать точку (режим перемещения точки);
    ///   4. как выбрать фантом (переключение варианта).
    ///
    /// Каждый шаг завершается САМ, когда оператор действительно выполнил действие —
    /// условие проверяется по фактическому состоянию State Machine (`FlowState`,
    /// `SelectionState`), а не по нажатию кнопки «Далее»: так обучение учит реальной
    /// работе. Кнопка «Далее» остаётся как ручной пропуск шага.
    ///
    /// ПОДСВЕТКА: нужная кнопка тулбара обводится пульсирующей рамкой
    /// (<see cref="KvHighlightFrame"/>), прямоугольник берётся у самой кнопки —
    /// интерфейс не перестраивается и не дублируется.
    ///
    /// ПРОГРЕСС сохраняется в PlayerPrefs (`KazistovVv.Tutorial.*`), поэтому обучение
    /// можно прервать в любой момент и продолжить позже (кнопка «Продолжить обучение»).
    /// Кнопка «Пропустить туториал» выключает подсказки, прогресс остаётся.
    ///
    /// Этот же модуль даёт экранную карточку для демонстрации (этап 3): `ShowCaption`.
    /// </summary>
    public class KvTutorial : MonoBehaviour
    {
        /// <summary>Ключ PlayerPrefs: номер текущего шага.</summary>
        public const string StepPrefsKey = "KazistovVv.Tutorial.Step";
        /// <summary>Ключ PlayerPrefs: обучение пройдено до конца.</summary>
        public const string DonePrefsKey = "KazistovVv.Tutorial.Done";
        /// <summary>Ключ PlayerPrefs: обучение было начато (для «продолжить»).</summary>
        public const string ActivePrefsKey = "KazistovVv.Tutorial.Active";

        public int sortingOrder = 210;

        public event Action<string> Message;

        // ================================================================= §36 (F1): ТУРЫ
        // Раньше обучение было одно (4 шага). Теперь туров ЧЕТЫРЕ, и прогресс каждого
        // хранится ОТДЕЛЬНО: «Основы» (как было), «Траектории», «Зоны», «ROS и сеть».
        // Ключи PlayerPrefs «Основ» оставлены без изменений — внешний код, который читает
        // Completed/StartedNotFinished/SavedStep, продолжает работать как раньше.

        /// <summary>Тур обучения (§36, F1).</summary>
        public enum KvTour
        {
            Basics = 0,
            Trajectories = 1,
            Zones = 2,
            Ros = 3
        }

        /// <summary>Ключ PlayerPrefs: выбранный тур.</summary>
        public const string TourPrefsKey = "KazistovVv.Tutorial.Tour";

        private static KvTour selectedTour = KvTour.Basics;
        private static bool tourLoaded;

        /// <summary>Выбранный тур (запоминается между запусками).</summary>
        public static KvTour SelectedTour
        {
            get
            {
                if (!tourLoaded)
                {
                    tourLoaded = true;
                    selectedTour = (KvTour)Mathf.Clamp(
                        PlayerPrefs.GetInt(TourPrefsKey, (int)KvTour.Basics), 0, 3);
                }
                return selectedTour;
            }
            set
            {
                tourLoaded = true;
                selectedTour = value;
                PlayerPrefs.SetInt(TourPrefsKey, (int)value);
                PlayerPrefs.Save();
                Debug.Log("[§36/F1] тур обучения: «" + TourLabel(value) + "»");
            }
        }

        public static string TourLabel(KvTour tour)
        {
            switch (tour)
            {
                case KvTour.Trajectories: return "Работа с траекториями";
                case KvTour.Zones: return "Работа с зонами";
                case KvTour.Ros: return "ROS и сеть";
                default: return "Основы";
            }
        }

        /// <summary>Ключи прогресса конкретного тура (у «Основ» — исторические ключи).</summary>
        public static string StepKeyFor(KvTour tour)
        {
            return tour == KvTour.Basics ? StepPrefsKey : StepPrefsKey + "." + (int)tour;
        }

        public static string DoneKeyFor(KvTour tour)
        {
            return tour == KvTour.Basics ? DonePrefsKey : DonePrefsKey + "." + (int)tour;
        }

        public static string ActiveKeyFor(KvTour tour)
        {
            return tour == KvTour.Basics ? ActivePrefsKey : ActivePrefsKey + "." + (int)tour;
        }

        /// <summary>Пройден ли тур (прогресс каждого тура хранится отдельно).</summary>
        public static bool TourCompleted(KvTour tour)
        {
            return PlayerPrefs.GetInt(DoneKeyFor(tour), 0) != 0;
        }

        /// <summary>Сводка прогресса по всем турам (для отчёта и меню).</summary>
        public static string ToursSummary()
        {
            System.Text.StringBuilder sb = new System.Text.StringBuilder();
            for (int i = 0; i < 4; i++)
            {
                KvTour tour = (KvTour)i;
                if (i > 0) sb.Append(" · ");
                sb.Append(TourLabel(tour)).Append(TourCompleted(tour) ? ": пройден" : ": не пройден");
            }
            return sb.ToString();
        }

        /// <summary>Один шаг обучения.</summary>
        private class Step
        {
            public string TitleKey;
            public string TextKey;
            public string HighlightCommand;      // id команды тулбара ("" — не подсвечивать)
            public string Hotkey;                // «Z», «X», «Enter», «ЛКМ»
            public Func<bool> Done;              // условие автозавершения
        }

        private readonly List<Step> steps = new List<Step>();
        private Canvas canvas;
        private RectTransform canvasRect;
        private KvHintCard card;
        private KvHighlightFrame highlight;
        private TrajectoryFlowController flow;
        private int stepIndex;
        private bool active;
        private bool captionMode;
        private int phantomIndexAtStepStart = -1;

        public bool Active { get { return active; } }
        public bool CaptionVisible { get { return card != null && card.Visible; } }
        public int StepIndex { get { return stepIndex; } }
        public int StepCount { get { return steps.Count; } }
        public KvHintCard Card { get { return card; } }

        /// <summary>Обучение пройдено до конца (сохраняется между запусками).</summary>
        public static bool Completed { get { return PlayerPrefs.GetInt(DoneKeyFor(SelectedTour), 0) != 0; } }
        /// <summary>Обучение было начато, но не закончено.</summary>
        public static bool StartedNotFinished
        {
            get
            {
                return PlayerPrefs.GetInt(ActiveKeyFor(SelectedTour), 0) != 0 && !Completed;
            }
        }
        /// <summary>Сохранённый шаг (для «продолжить позже»).</summary>
        public static int SavedStep { get { return PlayerPrefs.GetInt(StepKeyFor(SelectedTour), 0); } }

        // ================================================================== сборка

        public void Build(TrajectoryFlowController controller)
        {
            flow = controller;
            BuildSteps();

            // §36 (F1): шаги новых туров засчитываются по выполненным командам интерфейса —
            // подписка с защитой от двойной (обучение может пересобираться).
            KazistovVvUI.KvCommands.Executed -= OnCommandExecuted;
            KazistovVvUI.KvCommands.Executed += OnCommandExecuted;

            canvas = KvOverlayKit.CreateCanvas(transform, "KvTutorialCanvas", sortingOrder);
            canvasRect = (RectTransform)canvas.transform;
            card = KvHintCard.Create(canvasRect);
            highlight = KvHighlightFrame.Create(canvasRect);
            highlight.gameObject.SetActive(false);
        }

        /// <summary>
        /// ПАРНАЯ ОТПИСКА (пул «статические подписки»): `Build()` подписывается на
        /// статическое `KvCommands.Executed`, а статическое событие живёт дольше сцены —
        /// без снятия подписки уничтоженный компонент оставался бы обработчиком и держался
        /// бы в списке рассылки навсегда (утечка между сессиями). `OnDisable` покрывает
        /// выключение объекта, `OnDestroy` — уничтожение; отписка идемпотентна.
        /// Образец пары — `KvStatusBar.OnDestroy` / `KvModeBadge.OnDestroy`.
        /// </summary>
        private void OnDisable()
        {
            KazistovVvUI.KvCommands.Executed -= OnCommandExecuted;
        }

        private void OnDestroy()
        {
            KazistovVvUI.KvCommands.Executed -= OnCommandExecuted;
        }

        private void BuildSteps()
        {
            steps.Clear();

            // §36 (F1). Набор шагов зависит от ВЫБРАННОГО ТУРА. «Основы» — ровно те же
            // четыре шага, что и раньше (закрытый фикс этапа 2 не тронут); остальные туры
            // («Траектории», «Зоны», «ROS и сеть») добавляются ниже и имеют свой прогресс.
            switch (SelectedTour)
            {
                case KvTour.Trajectories:
                    BuildTrajectoryTour();
                    return;
                case KvTour.Zones:
                    BuildZoneTour();
                    return;
                case KvTour.Ros:
                    BuildRosTour();
                    return;
            }

            steps.Add(new Step
            {
                TitleKey = "tut.step1.title",
                TextKey = "tut.step1.text",
                HighlightCommand = "point.select",
                Hotkey = "Z + ЛКМ",
                Done = delegate
                {
                    return flow != null && flow.State != null && flow.State.hasPoint;
                }
            });

            steps.Add(new Step
            {
                TitleKey = "tut.step2.title",
                TextKey = "tut.step2.text",
                HighlightCommand = "path.select",
                Hotkey = "X + ЛКМ",
                Done = delegate
                {
                    if (flow == null || flow.State == null) return false;
                    FlowState phase = flow.State.phase;
                    return flow.State.selectedTrajectory >= 0 &&
                           (phase == FlowState.PhantomsMoving || phase == FlowState.RobotMoving);
                }
            });

            steps.Add(new Step
            {
                TitleKey = "tut.step3.title",
                TextKey = "tut.step3.text",
                HighlightCommand = "",
                Hotkey = "Enter · QWEASD · Esc",
                Done = delegate
                {
                    if (flow == null || flow.State == null) return false;
                    // Шаг засчитан, если оператор вошёл в режим перемещения точки
                    // и вышел из него (подтвердил или отменил) — то есть реально попробовал.
                    if (flow.State.phase == FlowState.PointMoveMode)
                    {
                        enteredMoveMode = true;
                        return false;
                    }
                    return enteredMoveMode;
                }
            });

            steps.Add(new Step
            {
                TitleKey = "tut.step4.title",
                TextKey = "tut.step4.text",
                HighlightCommand = "path.select",
                Hotkey = "X + ЛКМ",
                Done = delegate
                {
                    if (flow == null || flow.State == null) return false;
                    if (flow.State.phase != FlowState.PhantomsMoving) return false;
                    if (phantomIndexAtStepStart < 0) return false;
                    return flow.State.selectedTrajectory != phantomIndexAtStepStart;
                }
            });
        }

        private bool enteredMoveMode;

        // ------------------------------------------------------------------ §36 (F1): туры
        /// <summary>Последняя выполненная команда интерфейса — по ней засчитываются шаги туров.</summary>
        private string lastCommand = "";

        private void OnCommandExecuted(string id)
        {
            lastCommand = id;
        }

        /// <summary>Шаг тура, который засчитывается выполнением команды `id`.</summary>
        private Step CommandStep(string titleKey, string text, string commandId, string hotkey,
            string highlight)
        {
            string wanted = commandId;
            return new Step
            {
                TitleKey = titleKey,
                TextKey = text,
                HighlightCommand = string.IsNullOrEmpty(highlight) ? commandId : highlight,
                Hotkey = hotkey,
                Done = delegate { return lastCommand == wanted; }
            };
        }

        /// <summary>Шаг тура, который засчитывается открытием вкладки верстака.</summary>
        private static Step TabStep(string titleKey, string text, string tabKey, string hotkey,
            string highlight)
        {
            string wanted = tabKey;
            return new Step
            {
                TitleKey = titleKey,
                TextKey = text,
                HighlightCommand = highlight,
                Hotkey = hotkey,
                Done = delegate
                {
                    KvWorkbenchWindow window = KvWorkbenchWindow.Instance;
                    return window != null && window.Visible && window.ActiveKey == wanted;
                }
            };
        }

        /// <summary>§36 (F1). Тур «Работа с траекториями»: от точки до сравнения вариантов.</summary>
        private void BuildTrajectoryTour()
        {
            steps.Add(CommandStep("tut.tr.title1",
                "Выберите точку целью инструмента (Z + ЛКМ) — появятся варианты траекторий.",
                "point.select", "Z + ЛКМ", "point.select"));
            steps.Add(CommandStep("tut.tr.title2",
                "Подтвердите траекторию (X + ЛКМ) — останется один фантом и откроется пуск.",
                "path.select", "X + ЛКМ", "path.select"));
            steps.Add(TabStep("tut.tr.title3",
                "Откройте верстак (F2) и вкладку «Сглаживание» — там форма пути и плавность.",
                "smooth", "F2 · вкладка «Сглаживание»", "post.smooth"));
            steps.Add(TabStep("tut.tr.title4",
                "Вкладка «Таблица траекторий» (§36): сортировка по колонкам, подсветка лучших " +
                "и выгрузка CSV — сравните все варианты в одной таблице.",
                "trajtable", "F2 · вкладка «Таблица траекторий»", ""));
            steps.Add(TabStep("tut.tr.title5",
                "Вкладка «Задачи и поиск» (§36): автопоиск лучшей конфигурации по критерию " +
                "«время / энергия / зазор».",
                "tasks", "F2 · вкладка «Задачи и поиск»", ""));
        }

        /// <summary>§36 (F1). Тур «Работа с зонами»: зона запрета и её влияние на пуск.</summary>
        private void BuildZoneTour()
        {
            steps.Add(CommandStep("tut.zone.title1",
                "Поставьте зону запрета вокруг препятствия: «Зоны → Коробка».",
                "zone.box", "меню «Зоны»", "zone.box"));
            steps.Add(CommandStep("tut.zone.title2",
                "Откройте панель зон — видно список зон и их размеры.",
                "zone.panel", "кнопка «Зоны»", "zone.panel"));
            steps.Add(TabStep("tut.zone.title3",
                "Вкладка «Проверка перед пуском»: замечания по траектории и подтверждение оператора.",
                "validate", "F2 · вкладка «Проверка»", "valid.run"));
            steps.Add(CommandStep("tut.zone.title4",
                "Запустите пуск с проверкой — робот пойдёт только после подтверждения.",
                "valid.run", "кнопка «ПУСК с проверкой»", "valid.run"));
        }

        /// <summary>§36 (F1). Тур «ROS и сеть»: мост, дашборд и мобильный пульт.</summary>
        private void BuildRosTour()
        {
            steps.Add(TabStep("tut.ros.title1",
                "Вкладка «Сеть и совместная работа»: роли, участники и обмен состоянием.",
                "net", "F2 · вкладка «Сеть»", ""));
            steps.Add(CommandStep("tut.ros.title2",
                "Панель «ROS Bridge» (§36/E1): топики, латентность и подключение к ROS-TCP-Connector.",
                "ros.panel", "меню «Сервис → ROS»", ""));
            steps.Add(CommandStep("tut.ros.title3",
                "Подключите мост ROS кнопкой — состояние робота начинает публиковаться.",
                "ros.connect", "кнопка «Подключить»", ""));
            steps.Add(CommandStep("tut.ros.title4",
                "Включите веб-дашборд: состояние робота видно в браузере на 127.0.0.1.",
                "web.server", "кнопка «Веб-дашборд»", "web.server"));
        }

        // ================================================================== управление обучением

        /// <summary>Начать (или продолжить) обучение.</summary>
        public void StartTutorial(bool resume)
        {
            if (card == null) return;
            captionMode = false;
            active = true;
            enteredMoveMode = false;
            phantomIndexAtStepStart = -1;

            stepIndex = resume ? Mathf.Clamp(SavedStep, 0, Mathf.Max(0, steps.Count - 1)) : 0;
            if (!resume)
            {
                PlayerPrefs.SetInt(DoneKeyFor(SelectedTour), 0);
                PlayerPrefs.SetInt(StepKeyFor(SelectedTour), 0);
            }
            PlayerPrefs.SetInt(ActiveKeyFor(SelectedTour), 1);
            PlayerPrefs.Save();

            ShowCurrentStep();
            Report("туториал «" + TourLabel(SelectedTour) + "»: шаг " + (stepIndex + 1) + " из " +
                   steps.Count + (resume ? " (продолжение)" : ""));
        }

        /// <summary>Тумблер по клавише F3: включить/выключить обучение.</summary>
        public void Toggle()
        {
            if (active) Skip("кнопка интерфейса");
            else if (StartedNotFinished) StartTutorial(true);
            else StartTutorial(false);
        }

        /// <summary>«Пропустить туториал»: подсказки выключаются, прогресс сохраняется.</summary>
        public void Skip(string why)
        {
            active = false;
            captionMode = false;
            if (card != null) card.Hide();
            if (highlight != null) highlight.SetTarget(null);
            PlayerPrefs.SetInt(StepKeyFor(SelectedTour), stepIndex);
            PlayerPrefs.Save();
            Report("туториал прерван (" + why + ") · прогресс сохранён, шаг " + (stepIndex + 1) +
                   " — «Продолжить обучение»");
        }

        /// <summary>Начать обучение заново (кнопка после завершения).</summary>
        public void RestartTutorial()
        {
            PlayerPrefs.SetInt(DoneKeyFor(SelectedTour), 0);
            PlayerPrefs.SetInt(StepKeyFor(SelectedTour), 0);
            PlayerPrefs.Save();
            StartTutorial(false);
        }

        private void Complete()
        {
            active = false;
            PlayerPrefs.SetInt(DoneKeyFor(SelectedTour), 1);
            PlayerPrefs.SetInt(StepKeyFor(SelectedTour), steps.Count);
            PlayerPrefs.Save();

            if (card != null)
            {
                card.SetTitle(KvLocExtra.T("tut.title", "Обучение"));
                card.SetBody(KvLocExtra.T("tut.done", "Обучение пройдено — все шаги выполнены"));
                card.SetStep(steps.Count - 1, steps.Count);
                card.SetFooter(KvLocExtra.T("tut.progress",
                    "Прогресс сохраняется автоматически — обучение можно продолжить позже"));
                card.SetButtons(
                    new[] { KvLocExtra.T("tut.restart", "Начать заново"),
                            KvLocExtra.T("common.close", "Закрыть") },
                    new Action[] { RestartTutorial, delegate { if (card != null) card.Hide(); } });
                card.Show();
            }
            if (highlight != null) highlight.SetTarget(null);
            Report("туториал пройден полностью");
        }

        private void ShowCurrentStep()
        {
            if (card == null || steps.Count == 0) return;
            stepIndex = Mathf.Clamp(stepIndex, 0, steps.Count - 1);
            Step step = steps[stepIndex];

            card.SetTitle(KvLocExtra.T(step.TitleKey, step.TitleKey));
            string body = KvLocExtra.T(step.TextKey, "");
            if (!string.IsNullOrEmpty(step.Hotkey)) body += "\n\n" + step.Hotkey;
            card.SetBody(body);
            card.SetStep(stepIndex, steps.Count);
            card.SetFooter(KvLocExtra.T("tut.waiting",
                "Выполните действие в сцене — шаг завершится сам") + "   ·   " +
                KvLocExtra.T("tut.progress",
                    "Прогресс сохраняется автоматически — обучение можно продолжить позже"));

            bool last = stepIndex >= steps.Count - 1;
            card.SetButtons(
                new[]
                {
                    KvLocExtra.T("tut.skip", "Пропустить туториал"),
                    KvLocExtra.T("tut.manual", "Отметить выполненным"),
                    last ? KvLocExtra.T("common.close", "Закрыть") : KvLocExtra.T("tut.next", "Далее")
                },
                new Action[]
                {
                    delegate { Skip("кнопка «Пропустить туториал»"); },
                    delegate { MarkStepDone(); },
                    delegate { if (last) Skip("кнопка «Закрыть»"); else MarkStepDone(); }
                });

            card.Show();
            AimHighlight(step);
            PlayerPrefs.SetInt(StepKeyFor(SelectedTour), stepIndex);
            PlayerPrefs.Save();
        }

        private void AimHighlight(Step step)
        {
            if (highlight == null) return;
            RectTransform target = null;

            KazistovVvUIManager ui = KazistovVvUIManager.Instance;
            if (ui != null && !string.IsNullOrEmpty(step.HighlightCommand))
                target = ui.CommandButtonRect(step.HighlightCommand);

            highlight.SetTarget(target);
            if (target == null)
                Report("подсказка шага " + (stepIndex + 1) + ": кнопка тулбара скрыта — " +
                       "ориентируйтесь на текст подсказки");
        }

        /// <summary>
        /// Отметить текущий шаг выполненным (кнопка карточки «Отметить выполненным»,
        /// а также внешние вызовы — например диагностический прогон).
        /// </summary>
        public void MarkStepDone()
        {
            Advance(true);
        }

        private void Advance(bool manual)
        {
            if (!active) return;

            if (stepIndex >= steps.Count - 1)
            {
                Complete();
                return;
            }
            stepIndex++;
            if (steps[stepIndex].TitleKey == "tut.step4.title")
                phantomIndexAtStepStart = flow != null && flow.State != null
                    ? flow.State.selectedTrajectory : -1;
            ShowCurrentStep();
            Report("туториал: шаг " + (stepIndex + 1) + " из " + steps.Count +
                   (manual ? " (отмечен вручную)" : " (выполнен)"));
        }

        /// <summary>Кадровое обслуживание: проверка условия шага.</summary>
        public void Tick(float deltaTime)
        {
            if (!active || captionMode || card == null) return;
            if (flow == null)
            {
                KazistovVvUIManager ui = KazistovVvUIManager.Instance;
                if (ui != null) flow = ui.Flow;
                if (flow == null) return;
            }

            // Язык могли переключить на ходу — подписи шага обновляются.
            if (KvLoc.CurrentCode != lastLanguage)
            {
                lastLanguage = KvLoc.CurrentCode;
                ShowCurrentStep();
            }

            if (steps.Count == 0) return;
            Step step = steps[stepIndex];
            if (step.Done == null) return;
            bool done;
            try { done = step.Done(); }
            catch (Exception) { done = false; }
            if (done) Advance(false);
        }

        private string lastLanguage = "";

        // ================================================================== карточка для демонстрации (этап 3)

        /// <summary>Показать карточку с произвольным текстом (режим демонстрации).</summary>
        public void ShowCaption(string title, string body, string footer, string[] buttons,
            Action[] actions, int index = -1, int total = 0)
        {
            if (card == null) return;
            captionMode = true;
            if (highlight != null) highlight.SetTarget(null);
            card.SetTitle(title);
            card.SetBody(body);
            card.SetFooter(footer);
            if (total > 0) card.SetStep(index, total);
            card.SetButtons(buttons, actions);
            card.Show();
        }

        /// <summary>Скрыть карточку (демонстрация завершена, обучение выключено).</summary>
        public void HideCaption()
        {
            captionMode = false;
            if (card != null) card.Hide();
            if (highlight != null) highlight.SetTarget(null);
        }

        /// <summary>Просто скрыть карточку, не меняя режим (используется при выходе из демо).</summary>
        public void HideCardOnly()
        {
            if (card != null) card.Hide();
        }

        private void Report(string text)
        {
            if (string.IsNullOrEmpty(text)) return;
            Debug.Log("[Tutorial] " + text);
            if (Message != null) Message(text);
        }
    }
}
