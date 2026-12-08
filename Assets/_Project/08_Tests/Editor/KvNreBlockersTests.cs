// ================================================================================================
//  KvNreBlockersTests.cs — EditMode-тесты пула «NRE»: шесть блокеров NullReference из ревью.
//
//  ОТКУДА ЗАДАЧА. Ревью нашло шесть мест, где непроверенная ссылка роняла кадр исключением:
//    1) команда макроса «пауза» при не подключённом `flow` (KvAutomation);
//    2) `TickOverload` при не привязанном `stage3` (KvSafetyTools);
//    3) `Update` контроллера клавиатуры без `InputManager.Instance` (KeyboardController);
//    4) `Update` постановки без `InputManager.Instance`/`indicator` (PlacementController);
//    5) `Play()` без `recorder`/`robot` (TrajectoryPlayer);
//    6) запись траектории в файл без защиты (TrajectoryRecorder) — уже закрыта волной P2-9,
//       здесь — поведенческая регрессия: отказ записи не должен терять точки и не должен
//       ронять останов записи.
//
//  ПРАВИЛО TDD. Каждая проверка написана так, чтобы на дефектном коде ПАДАТЬ: исключение
//  ловится `Assert.DoesNotThrow`, поэтому NRE внутри `Update`/`Tick`/`Play` — это красный тест,
//  а минимальный фикс рядом делает его зелёным. Тесты выполняют те же вызовы, что и кадр
//  приложения (`Update` — через отражение, `Tick`/`Play` — напрямую).
//
//  P4-3. Файлы исходников тесты НЕ читают: проверяется только живое поведение — исключение
//  есть/нет, контроллер выключился, точки на месте.
//
//  ЧИСТКА. Статические ссылки проекта (`InputManager.Instance`, `SettingsData.Instance`,
//  `KvStageHub3.Instance`) сохраняются и возвращаются в `finally`, объекты сцены снимаются
//  `DestroyImmediate` — прогон идемпотентен и не зависит от порядка тестов.
// ================================================================================================

using System.Reflection;
using System.Text.RegularExpressions;
using KazistovVvFeatures;
using NUnit.Framework;
using TrajectoryCore;
using UnityEngine;
using UnityEngine.TestTools;

// Мёртвые (помеченные [Obsolete]) компоненты здесь проверяются НЕ как рабочие, а как
// непадающие: правило проекта — сначала метка с причиной, и пул «NRE» лечит именно кадры,
// которые роняло исключение. Предупреждение CS0618 гасим честно, а не убирая проверку.
#pragma warning disable 0618

namespace KazistovVvTests
{
    /// <summary>Пул «NRE»: шесть блокеров NullReference — поведение вместо исключения.</summary>
    [Category(KvTestCategories.Fast)]
    public class KvNreBlockersTests
    {
        // ------------------------------------------------------------------ инфраструктура

        /// <summary>Вызвать приватный `Update()` компонента — в EditMode Unity сам его не зовёт.</summary>
        private static void InvokeUpdate(Component target)
        {
            MethodInfo update = target.GetType().GetMethod(
                "Update", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(update, target.GetType().Name + ": метод Update не найден");
            update.Invoke(target, null);
        }

        // ================================================================ 1. макрос «пауза»

        /// <summary>
        /// «ПАУЗА» БЕЗ ПОТОКА РОБОТА — ОШИБКА МАКРОСА, А НЕ ПАДЕНИЕ КАДРА.
        ///
        /// ЧТО БЫЛО. `case "pause":` обращался к `flow.Motion`, не проверяя `flow`. Макрос,
        /// запущенный до подключения потока (компонент добавлен вручную, сцена не
        /// докомплектована), ронял выполнение NullReferenceException — вместе со всем кадром.
        ///
        /// ЧТО СТАЛО. Как в `RunHome`/`RunMoveTo`/`RunSelected`: `Fail(line, …)` — ошибка
        /// макроса с номером строки, движок останавливается и сообщает причину.
        /// </summary>
        [Test]
        public void MacroPause_WithoutFlow_ReportsMacroErrorInsteadOfCrash()
        {
            KvScriptEngine engine = new KvScriptEngine();

            Assert.IsTrue(engine.Run("пауза()", "NRE_пауза"),
                "предусловие: макрос «пауза» должен разбираться и запускаться");

            Assert.DoesNotThrow(() => engine.Tick(0.05f),
                "макрос «пауза» без подключённого потока робота не должен ронять кадр (NRE)");
            Assert.IsFalse(engine.Running, "макрос обязан остановиться, а не продолжить выполнение");
            Assert.IsNotNull(engine.LastError, "оператор обязан увидеть ошибку макроса, а не исключение");
            StringAssert.Contains("робот не определён", engine.LastError.message,
                "сообщение ошибки макроса обязано называть причину: " + engine.LastError.message);
        }

        // ================================================================ 2. перегрузка

        /// <summary>
        /// ПЕРЕГРУЗКА БЕЗ `stage3` — ВЫХОД ИЗ ШАГА, А НЕ NRE.
        ///
        /// ЧТО БЫЛО. `TickOverload` обращался к `stage3.Payload.JointTorques(…)`, хотя хаб
        /// этапов 7–12 может быть не привязан (не создан или уничтожен) — исключение внутри
        /// кадрового шага безопасности.
        ///
        /// ЧТО СТАЛО. Паттерн `GravityTorque`: `KvStageHub3 h = stage3 ?? KvStageHub3.Current;`
        /// и возврат, если ни хаба, ни модели нагрузки нет. `KvStageHub3.Instance` в тесте
        /// принудительно пуст (иначе поведение зависело бы от чужого состояния синглтона).
        /// </summary>
        [Test]
        public void FailureOverload_WithoutStageHub3_ReturnsFromTickWithoutCrash()
        {
            PropertyInfo hubInstance = typeof(KvStageHub3).GetProperty("Instance");
            Assert.IsNotNull(hubInstance, "KvStageHub3.Instance — публичное свойство");
            MethodInfo hubSetter = hubInstance.GetSetMethod(true);
            Assert.IsNotNull(hubSetter, "у KvStageHub3.Instance есть приватный сеттер");

            KvStageHub3 savedHub = KvStageHub3.Instance;
            GameObject flowHost = new GameObject("KvNre_FlowHost");
            try
            {
                hubSetter.Invoke(null, new object[] { null });   // синглтон пуст — детерминизм

                TrajectoryFlowController flow = flowHost.AddComponent<TrajectoryFlowController>();
                PropertyInfo ready = typeof(PoseValidator).GetProperty("Ready");
                Assert.IsNotNull(ready, "PoseValidator.Ready — публичное свойство с приватным сеттером");
                ready.SetValue(flow.Validator, true, null);      // «робот определён» — без сцены

                KvFailureSimulator sim = new KvFailureSimulator();
                sim.Bind(flow, null, null);                      // stage3 НЕ привязан
                sim.Start(KvFailureKind.Overload);
                Assert.IsTrue(sim.Active, "предусловие: имитация перегрузки должна запуститься");

                Assert.DoesNotThrow(() => sim.Tick(0.1f),
                    "шаг перегрузки без привязанного хаба нагрузки не должен ронять кадр (NRE)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(flowHost);
                hubSetter.Invoke(null, new object[] { savedHub });
            }
        }

        // ================================================================ 3. контроллер клавиатуры

        /// <summary>
        /// БЕЗ `InputManager` — ЛОГ И ОТКЛЮЧЕНИЕ КОНТРОЛЛЕРА, А НЕ NRE.
        ///
        /// ЧТО БЫЛО. Первым же обращением `InputManager.Instance.Movement` (само поле —
        /// статическое) при пустом синглтоне кадр падал.
        ///
        /// ЧТО СТАЛО. Причина пишется в журнал, и контроллер выключается сам: без ввода ему
        /// нечего считать, а мёртвый `Update` не должен крутиться каждый кадр.
        /// </summary>
        [Test]
        public void KeyboardController_WithoutInputManager_LogsAndDisablesController()
        {
            InputManager saved = InputManager.Instance;
            GameObject host = new GameObject("KvNre_KeyboardHost");
            try
            {
                InputManager.Instance = null;
                KeyboardController controller = host.AddComponent<KeyboardController>();

                LogAssert.Expect(LogType.Log, new Regex(@"InputManager недоступен"));
                Assert.DoesNotThrow(() => InvokeUpdate(controller),
                    "Update без InputManager не должен ронять кадр (NRE)");
                Assert.IsFalse(controller.enabled,
                    "без ввода контроллер обязан отключиться сам, а не крутиться вхолостую");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                InputManager.Instance = saved;
            }
        }

        // ================================================================ 4. постановка (VR)

        /// <summary>
        /// БЕЗ `InputManager` — РАННИЙ ВЫХОД ИЗ `Update` (ОБРАЗЕЦ `PoseSelector`).
        /// </summary>
        [Test]
        public void PlacementController_WithoutInputManager_ReturnsEarly()
        {
            InputManager saved = InputManager.Instance;
            GameObject host = new GameObject("KvNre_PlacementHost");
            try
            {
                InputManager.Instance = null;
                PlacementController placement = host.AddComponent<PlacementController>();
                placement.indicator = null;

                Assert.DoesNotThrow(() => InvokeUpdate(placement),
                    "Update без InputManager не должен ронять кадр (NRE)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                InputManager.Instance = saved;
            }
        }

        /// <summary>
        /// БЕЗ `indicator` — РАННИЙ ВЫХОД ИЗ `UPDATE` (ВВОД ЕСТЬ, ИНДИКАТОРА НЕТ).
        ///
        /// ЧТО БЫЛО. Луч рисовался и в обеих ветках трогал `indicator.SetActive(…)`, поэтому
        /// компонент без индикатора ронял кадр независимо от результата луча.
        /// </summary>
        [Test]
        public void PlacementController_WithoutIndicator_ReturnsEarly()
        {
            InputManager saved = InputManager.Instance;
            GameObject placementHost = new GameObject("KvNre_PlacementNoIndicator");
            GameObject inputHost = new GameObject("KvNre_InputHost");
            try
            {
                InputManager.Instance = inputHost.AddComponent<InputManager>();
                PlacementController placement = placementHost.AddComponent<PlacementController>();
                placement.indicator = null;

                Assert.DoesNotThrow(() => InvokeUpdate(placement),
                    "Update без индикатора не должен ронять кадр (NRE)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(placementHost);
                UnityEngine.Object.DestroyImmediate(inputHost);
                InputManager.Instance = saved;
            }
        }

        // ================================================================ 5. воспроизведение

        /// <summary>
        /// `Play()` БЕЗ ЗАПИСИ — ДИАГНОСТИКА ОПЕРАТОРУ И ВЫХОД, А НЕ NRE.
        /// </summary>
        [Test]
        public void TrajectoryPlayer_PlayWithoutRecorder_LogsErrorAndStaysIdle()
        {
            GameObject host = new GameObject("KvNre_PlayerNoRecorder");
            try
            {
                TrajectoryPlayer player = host.AddComponent<TrajectoryPlayer>();
                Assert.IsNull(player.recorder, "предусловие: запись не назначена");

                LogAssert.Expect(LogType.Error, new Regex(@"recorder не назначен"));
                Assert.DoesNotThrow(() => player.Play(),
                    "Play без recorder не должен ронять кадр (NRE)");
                Assert.IsFalse(player.IsPlaying, "воспроизведение не должно начаться без записи");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>
        /// `Play()` БЕЗ РОБОТА — ТО ЖЕ САМОЕ ДО ЗАПУСКА КОРУТИНЫ.
        ///
        /// ЧТО БЫЛО. `isPlaying = true` выставлялось ДО обращения к `robot.SetTarget`, так что
        /// даже без падения плеер заявлял «играет», хотя ничего не ведёт. Запись при этом
        /// обязаны иметь две точки — иначе сработает ранний выход по числу точек и проверка
        /// робота будет недостижима.
        /// </summary>
        [Test]
        public void TrajectoryPlayer_PlayWithoutRobot_LogsErrorAndStaysIdle()
        {
            GameObject playerHost = new GameObject("KvNre_PlayerNoRobot");
            GameObject recorderHost = new GameObject("KvNre_RecorderHost");
            try
            {
                TrajectoryPlayer player = playerHost.AddComponent<TrajectoryPlayer>();
                TrajectoryRecorder recorder = recorderHost.AddComponent<TrajectoryRecorder>();
                player.recorder = recorder;
                recorder.GetTrajectory().Add(new TrajectoryPoint { time = 0f });
                recorder.GetTrajectory().Add(new TrajectoryPoint { time = 1f });
                Assert.IsNull(player.robot, "предусловие: робот не назначен");

                LogAssert.Expect(LogType.Error, new Regex(@"робот не назначен"));
                Assert.DoesNotThrow(() => player.Play(),
                    "Play без робота не должен ронять кадр (NRE)");
                Assert.IsFalse(player.IsPlaying,
                    "воспроизведение не должно объявить себя запущенным без робота");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(playerHost);
                UnityEngine.Object.DestroyImmediate(recorderHost);
            }
        }

        // ================================================================ 6. запись в файл

        /// <summary>
        /// ОТКАЗ ЗАПИСИ ФАЙЛА НЕ ТЕРЯЕТ ТОЧКИ И НЕ РОНИТ ОСТАНОВКУ ЗАПИСИ.
        ///
        /// ЧТО БЫЛО (до волны P2-9). `File.WriteAllText` шёл без `try/catch` и без
        /// `Directory.CreateDirectory`: несуществующий каталог из настроек или занятый файл
        /// бросали исключение из `StopRecording` — траектория, уже объявленная «записанной»,
        /// терялась целиком.
        ///
        /// ЧТО ПРОВЕРЯЕТСЯ ЗДЕСЬ (регрессия, а не новый фикс: защита в коде уже есть). Каталогом
        /// назначается ФАЙЛ — `Directory.CreateDirectory` на нём обязан отказать, сообщение
        /// обязано уйти в журнал как ошибка, а точки — остаться в памяти для повторного
        /// сохранения. Падение или молчаливая потеря данных = провал теста.
        /// </summary>
        [Test]
        public void TrajectoryRecorder_SaveFailure_KeepsPointsAndReportsError()
        {
            SettingsData savedSettings = SettingsData.Instance;
            string tempRoot = System.IO.Path.Combine(
                System.IO.Path.GetTempPath(), "kv_nre_" + System.Guid.NewGuid().ToString("N"));
            string blocker = System.IO.Path.Combine(tempRoot, "trajectory_dir.blocked");
            GameObject recorderHost = new GameObject("KvNre_SaveHost");
            SettingsData settings = null;
            try
            {
                System.IO.Directory.CreateDirectory(tempRoot);
                System.IO.File.WriteAllText(blocker, "файл вместо каталога");

                settings = ScriptableObject.CreateInstance<SettingsData>();
                SettingsData.Instance = settings;
                settings.autoSaveTrajectory = true;
                settings.trajectorySavePath = blocker;   // каталогом быть не может — запись откажет

                TrajectoryRecorder recorder = recorderHost.AddComponent<TrajectoryRecorder>();
                recorder.GetTrajectory().Add(new TrajectoryPoint { time = 0f });
                recorder.GetTrajectory().Add(new TrajectoryPoint { time = 1f });

                LogAssert.Expect(LogType.Error, new Regex(@"НЕ сохранено"));
                Assert.DoesNotThrow(() => recorder.StopRecording(),
                    "отказ записи файла не должен ронять остановку записи");
                Assert.AreEqual(2, recorder.GetTrajectory().Count,
                    "точки обязаны остаться в памяти — оператор должен иметь возможность "
                    + "сохранить запись повторно");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(recorderHost);
                if (settings != null) UnityEngine.Object.DestroyImmediate(settings);
                SettingsData.Instance = savedSettings;
                try
                {
                    if (System.IO.Directory.Exists(tempRoot))
                        System.IO.Directory.Delete(tempRoot, true);
                }
                catch { /* уборка не должна ломать тест */ }
            }
        }
    }
}

#pragma warning restore 0618
