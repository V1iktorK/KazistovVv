// ================================================================================================
//  KvFinalBlockersTests.cs — EditMode-тесты финального пула «3 блокера» ревью.
//
//  ОТКУДА ЗАДАЧА. Ревью нашло три места, где горячий путь или файловый ввод-вывод работали без
//  защиты:
//    1) `KvOverlayKit.ScreenRect` — `new Vector3[4]` на КАЖДЫЙ вызов, а вызывается он из
//       `KvHighlightFrame.Update` (пульсирующая рамка): новый массив углов каждый кадр;
//    2) `TrajectoryRecorder.Update` при записи — `new TrajectoryPoint` и `new float[]` из
//       `GetJointAngles()` на каждый сэмпл; частота и лимит закрыты волной P2-9, здесь —
//       закрепление контракта частоты ~20 Гц, лимита с сообщением и ПЕРЕИСПОЛЬЗОВАНИЯ буфера
//       углов (массивы прошлой записи возвращаются в пул, `GetJointAngles(buffer)` без
//       аллокаций);
//    3) `SettingsMenu.SaveSettings/LoadSettings` — `File.WriteAllText/ReadText` без try/catch и
//       без валидации JSON: отказ диска ронял вызов исключением, битый файл оставлял в
//       настройках полустарые значения.
//
//  ПРАВИЛО TDD. Каждый тест написан так, чтобы на дефектном коде ПАДАТЬ: аллокации — наблюдателем
//  `GC.Alloc` из Test Framework, частота/лимит — поведением `SampleFrame` (на старом коде метода
//  нет — сборка красная), файловые отказы — `Assert.DoesNotThrow` (исключение из метода = провал).
//
//  P4-3. Файлы исходников тесты НЕ читают: только живое поведение — расход GC, частота/лимит
//  сэмплов, переживание отказа записи и откат на дефолты при битом JSON.
//
//  ЧИСТКА. Статические ссылки проекта (`SettingsData.Instance`) сохраняются и возвращаются в
//  `finally`, объекты снимаются `DestroyImmediate` — прогон идемпотентен и не зависит от порядка
//  тестов.
// ================================================================================================

using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.RegularExpressions;
using KazistovVvFeatures;                       // KvOverlayKit
using KazistovVvUI;                             // KvUiStates (плашка ошибок оператору)
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;                    // LogAssert
using UnityEngine.TestTools.Constraints;        // расширение AllocatingGCMemory()
using Is = UnityEngine.TestTools.Constraints.Is;

// Мёртвые (помеченные [Obsolete]) компоненты здесь проверяются НЕ как рабочие, а как непадающие:
// правило проекта — сначала метка с причиной, а пул «3 блокера» лечит кадры, которые роняло
// исключение. Предупреждение CS0618 гасим честно, а не убирая проверку.
#pragma warning disable 0618

namespace KazistovVvTests
{
    /// <summary>Финальный пул «3 блокера»: GC в Update, частота/лимит записи, защита файла настроек.</summary>
    [Category(KvTestCategories.Fast)]
    public class KvFinalBlockersTests
    {
        // ==================================================================== вспомогательное

        /// <summary>Записать приватное поле компонента (путь к файлу настроек задаётся тестом).</summary>
        private static void SetPrivateField(object target, string name, object value)
        {
            FieldInfo field = target.GetType().GetField(name,
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field,
                "у " + target.GetType().Name + " нет поля «" + name + "» — тест устарел");
            field.SetValue(target, value);
        }

        /// <summary>Идёт ли запись (приватный флаг `isRecording` — наблюдается, а не предполагается).</summary>
        private static bool RecorderIsRecording(TrajectoryRecorder recorder)
        {
            FieldInfo field = typeof(TrajectoryRecorder).GetField("isRecording",
                BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.IsNotNull(field, "у TrajectoryRecorder нет поля isRecording — тест устарел");
            return (bool)field.GetValue(recorder);
        }

        /// <summary>
        /// Риг записи: рекордер + робот. `tcp` обязателен — `SampleFrame` проверяет его так же,
        /// как это делал `Update`.
        /// </summary>
        private static TrajectoryRecorder MakeRecorder(GameObject recorderHost, GameObject robotHost)
        {
            TrajectoryRecorder recorder = recorderHost.AddComponent<TrajectoryRecorder>();
            RobotController robot = robotHost.AddComponent<RobotController>();
            robot.tcp = robotHost.transform;
            recorder.robot = robot;
            return recorder;
        }

        // ========================================== 1. KV OVERLAY KIT — РАМКА БЕЗ МУСОРА В КАДР

        /// <summary>
        /// `ScreenRect` НЕ АЛЛОЦИРУЕТ В ГОРЯЧЕМ ПУТИ.
        ///
        /// ЧТО БЫЛО. Метод создавал `new Vector3[4]` на каждый вызов, а зовётся он из
        /// `KvHighlightFrame.Update` — пульсирующая рамка подсветки рождала новый массив углов
        /// каждый кадр (90 раз в секунду в шлеме): чистый мусор ради четырёх углов, которые
        /// одинаковы от кадра к кадру.
        ///
        /// ЧТО СТАЛО. Буфер общий (`static readonly Vector3[4]` в `KvOverlayKit`), вызов
        /// синхронный и однопоточный (главный поток Unity) — аллокаций нет.
        ///
        /// ГРАНИЦА ЧЕСТНОСТИ. Замер — наблюдателем `GC.Alloc` из Test Framework на прогоне из
        /// 500 вызовов после прогрева: на старом коде это 500 массивов (тест красный), на новом —
        /// ноль.
        /// </summary>
        [Test]
        public void OverlayScreenRect_HotPath_AllocatesNothing()
        {
            GameObject host = new GameObject("KvFinal_ScreenRect", typeof(RectTransform));
            try
            {
                RectTransform target = (RectTransform)host.transform;
                ScreenRectLoop(target, 10);              // прогрев: JIT первого входа — вне замера

                TestDelegate probe = () => ScreenRectLoop(target, 500);
                probe();                                 // прогрев самого делегата
                Assert.That(probe, Is.Not.AllocatingGCMemory(),
                    "ScreenRect аллоцирует в горячем пути: рамка пульсирует в Update и каждый " +
                    "кадр рождает новый массив Vector3[4] (мусор в шлеме на 90 Гц)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
            }
        }

        /// <summary>Прогон `ScreenRect` — тело измеряемого делегата (само по себе без аллокаций).</summary>
        private static void ScreenRectLoop(RectTransform target, int count)
        {
            Vector2 center, size;
            for (int i = 0; i < count; i++)
                KvOverlayKit.ScreenRect(target, out center, out size);
        }

        // ================================= 2. TRAJECTORY RECORDER — ЧАСТОТА, ЛИМИТ, БУФЕР УГЛОВ

        /// <summary>
        /// ЗАПИСЬ ИДЁТ ФИКСИРОВАННОЙ ЧАСТОТОЙ ~20 Гц ПО ТАЙМЕРУ.
        ///
        /// ЧТО БЫЛО. Точка добавлялась на КАЖДОМ кадре: 90 сэмплов в секунду в шлеме — список
        /// рос втрое быстрее, чем нужно ручному движению, и втрое быстрее съедал лимит.
        ///
        /// ЧТО ПРОВЕРЯЕТСЯ. Первый сэмпл сразу, внутри интервала — пропуск, через интервал —
        /// сэмпл; сам интервал закреплён контрактом ~20 Гц (0,05 с — как у живой записи
        /// `KvRecordingService.rate = 20` и как в комментарии лимита «~10 минут на 20 Гц»).
        /// </summary>
        [Test]
        public void TrajectoryRecorder_SamplesAtFixedRate_TwentyHertz()
        {
            GameObject recorderHost = new GameObject("KvFinal_RecorderRate");
            GameObject robotHost = new GameObject("KvFinal_RobotRate");
            try
            {
                TrajectoryRecorder recorder = MakeRecorder(recorderHost, robotHost);
                recorder.StartRecording();

                Assert.IsTrue(recorder.SampleFrame(10f),
                    "первый сэмпл обязан пройти сразу после старта записи");
                Assert.IsFalse(recorder.SampleFrame(10.01f),
                    "внутри интервала частоты сэмпл не берётся — иначе запись снова кадровая");
                Assert.IsFalse(recorder.SampleFrame(10.049f),
                    "чуть раньше границы интервала — всё ещё пропуск");
                Assert.IsTrue(recorder.SampleFrame(10.05f),
                    "через интервал частоты сэмпл обязан пройти");
                Assert.AreEqual(2, recorder.PointCount,
                    "за два разрешённых интервала — ровно две точки");

                Assert.That(TrajectoryRecorder.MinPointIntervalSeconds, Is.InRange(0.04f, 0.06f),
                    "контракт частоты записи — ~20 Гц (0,05 с): быстрее ручного движения не нужно, " +
                    "а лимит MaxPoints рассчитан на 10 минут именно при 20 Гц");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(recorderHost);
                UnityEngine.Object.DestroyImmediate(robotHost);
            }
        }

        /// <summary>
        /// ЛИМИТ СЭМПЛОВ ОСТАНАВЛИВАЕТ ЗАПИСЬ С СООБЩЕНИЕМ.
        ///
        /// Закрепление P2-9 (поведенчески, а не текстом исходника): при `MaxPoints` сэмпл больше
        /// не берётся, точки сверх лимита не добавляются, запись останавливается с предупреждением
        /// в журнале — оператор видит причину, а список не растёт без границы.
        /// </summary>
        [Test]
        public void TrajectoryRecorder_SampleLimit_StopsRecording_WithWarning()
        {
            GameObject recorderHost = new GameObject("KvFinal_RecorderLimit");
            GameObject robotHost = new GameObject("KvFinal_RobotLimit");
            SettingsData savedInstance = SettingsData.Instance;
            SettingsData settings = null;
            try
            {
                settings = ScriptableObject.CreateInstance<SettingsData>();
                SettingsData.Instance = settings;
                settings.autoSaveTrajectory = false;     // остановка без записи файла — тест чистый

                TrajectoryRecorder recorder = MakeRecorder(recorderHost, robotHost);
                recorder.StartRecording();
                for (int i = 0; i < TrajectoryRecorder.MaxPoints; i++)
                    recorder.GetTrajectory().Add(new TrajectoryPoint { time = i });

                LogAssert.Expect(LogType.Warning, new Regex("достигнут предел"));
                Assert.IsFalse(recorder.SampleFrame(999f),
                    "сэмпл сверх лимита браться не должен — иначе список растёт без границы");
                Assert.AreEqual(TrajectoryRecorder.MaxPoints, recorder.PointCount,
                    "точки сверх лимита не добавляются");
                Assert.IsFalse(RecorderIsRecording(recorder),
                    "при достижении лимита запись обязана остановиться (иначе кадр за кадром " +
                    "пишется одно и то же предупреждение)");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(recorderHost);
                UnityEngine.Object.DestroyImmediate(robotHost);
                if (settings != null) UnityEngine.Object.DestroyImmediate(settings);
                SettingsData.Instance = savedInstance;
            }
        }

        /// <summary>
        /// ЧАСТОТНЫЙ ПРОПУСК В ГОРЯЧЕМ ПУТИ НЕ АЛЛОЦИРУЕТ.
        ///
        /// 75% кадров при 20 Гц в шлеме на 90 Гц — это пропуск сэмпла. Путь обязан быть бесплатным:
        /// ни строки, ни массива, ни коробки на каждый пропущенный кадр.
        /// </summary>
        [Test]
        public void TrajectoryRecorder_FrequencyGate_AllocatesNothing()
        {
            GameObject recorderHost = new GameObject("KvFinal_RecorderGate");
            GameObject robotHost = new GameObject("KvFinal_RobotGate");
            try
            {
                TrajectoryRecorder recorder = MakeRecorder(recorderHost, robotHost);
                recorder.StartRecording();
                recorder.SampleFrame(0f);                // первый сэмпл — вне замера

                TestDelegate probe = () =>
                {
                    for (int i = 0; i < 500; i++)
                        recorder.SampleFrame(0.001f);     // весь прогон внутри интервала — пропуск
                };
                probe();                                 // прогрев делегата (JIT первого входа)
                Assert.That(probe, Is.Not.AllocatingGCMemory(),
                    "частотный пропуск в Update (путь 90 раз в секунду) аллоцирует — " +
                    "горячий путь обязан работать без мусора");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(recorderHost);
                UnityEngine.Object.DestroyImmediate(robotHost);
            }
        }

        /// <summary>
        /// БУФЕР УГЛОВ ПЕРЕИСПОЛЬЗУЕТСЯ, А У КАЖДОЙ ТОЧКИ — СВОИ УГЛЫ.
        ///
        /// ЧТО БЫЛО. `robot.GetJointAngles()` создавал НОВЫЙ `float[]` на каждый сэмпл: запись
        /// из 12000 точек рождала 12000 массивов, а после новой записи — ещё 12000.
        ///
        /// ЧТО СТАЛО. Размер запрашивается без аллокаций (`GetJointAngles(null)`), массив берётся
        /// из пула (углы ПРОШЛОЙ записи возвращаются в пул при старте новой) и заполняется в тот же
        /// буфер. Проверяется и обратная сторона: точки внутри одной записи обязаны хранить
        /// РАЗНЫЕ массивы — общий буфер на все точки молча испортил бы запись.
        /// </summary>
        [Test]
        public void TrajectoryRecorder_AngleBuffers_ReusedAcrossRecordings()
        {
            GameObject recorderHost = new GameObject("KvFinal_RecorderAngles");
            GameObject robotHost = new GameObject("KvFinal_RobotAngles");
            try
            {
                // Робот с тремя суставами: буфер углов обязан быть длины 3 и заполняться по-настоящему.
                SixAxisController robot = robotHost.AddComponent<SixAxisController>();
                var joints = new Transform[3];
                for (int i = 0; i < 3; i++)
                {
                    GameObject joint = new GameObject("Joint" + (i + 1));
                    joint.transform.SetParent(robotHost.transform);
                    joints[i] = joint.transform;
                }
                robot.jointTransforms = joints;
                robot.tcp = robotHost.transform;

                TrajectoryRecorder recorder = recorderHost.AddComponent<TrajectoryRecorder>();
                recorder.robot = robot;

                const int samples = 30;

                recorder.StartRecording();
                for (int i = 0; i < samples; i++)
                    Assert.IsTrue(recorder.SampleFrame(i * 0.06f),
                        "сэмпл " + i + " первой записи пропал — частота 20 Гц нарушена");
                var firstRound = new List<TrajectoryPoint>(recorder.GetTrajectory());

                recorder.StartRecording();               // массивы углов уходят в пул
                for (int i = 0; i < samples; i++)
                    Assert.IsTrue(recorder.SampleFrame(i * 0.06f),
                        "сэмпл " + i + " второй записи пропал — частота 20 Гц нарушена");
                var secondRound = recorder.GetTrajectory();

                Assert.AreEqual(samples, firstRound.Count, "первая запись неполная");
                Assert.AreEqual(samples, secondRound.Count, "вторая запись неполная");

                for (int i = 0; i < samples; i++)
                {
                    Assert.AreEqual(3, secondRound[i].jointAngles.Length,
                        "буфер углов заполнен по числу суставов робота (GetJointAngles(buffer))");
                    Assert.AreSame(firstRound[i].jointAngles, secondRound[i].jointAngles,
                        "массив углов переиспользуется из пула — `new float[]` на каждый сэмпл " +
                        "должен исчезнуть (точка " + i + ")");
                }

                for (int i = 1; i < samples; i++)
                    Assert.AreNotSame(secondRound[0].jointAngles, secondRound[i].jointAngles,
                        "каждая точка записи хранит СВОИ углы — общий буфер на все точки молча " +
                        "испортил бы данные записи");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(recorderHost);
                UnityEngine.Object.DestroyImmediate(robotHost);
            }
        }

        // ===================================== 3. SETTINGS MENU — ОТКАЗ ФАЙЛА НЕ РОНИТ ВЫЗОВ

        /// <summary>
        /// ОТКАЗ ЗАПИСИ НЕ РОНИТ ВЫЗОВ И ДОХОДИТ ДО ОПЕРАТОРА.
        ///
        /// ЧТО БЫЛО. `File.WriteAllText` без try/catch: каталог на месте файла (неверный путь из
        /// настроек, диск недоступен) — исключение прямо из `SaveSettings`, оператор видит только
        /// падение без причины.
        ///
        /// ЧТО ПРОВЕРЯЕТСЯ. Вызов завершается спокойно (`DoesNotThrow`), причина уходит в журнал
        /// как ошибка И на плашку ошибок оператору (`KvUiStates.ReportError` — ErrorCount растёт,
        /// LastError назван).
        /// </summary>
        [Test]
        public void SettingsMenu_SaveFailure_DoesNotThrow_AndShowsOperatorMessage()
        {
            GameObject host = new GameObject("KvFinal_SettingsMenu");
            SettingsData savedInstance = SettingsData.Instance;
            SettingsData settings = null;
            string blockedPath = Path.Combine(Path.GetTempPath(),
                "kv_final_blocked_" + System.Guid.NewGuid().ToString("N"));
            try
            {
                settings = ScriptableObject.CreateInstance<SettingsData>();
                SettingsData.Instance = settings;

                SettingsMenu menu = host.AddComponent<SettingsMenu>();
                SetPrivateField(menu, "settings", settings);
                Directory.CreateDirectory(blockedPath);  // каталог на месте файла — запись обязана отказать
                SetPrivateField(menu, "saveFilePath", blockedPath);

                int errorsBefore = KvUiStates.ErrorCount;
                LogAssert.Expect(LogType.Error, new Regex("сохранение настроек не выполнено"));
                Assert.DoesNotThrow(() => menu.SaveSettings(),
                    "отказ записи настроек не должен ронять вызов исключением — кадр/кнопка " +
                    "оператора не должны падать из-за недоступного файла");
                Assert.Greater(KvUiStates.ErrorCount, errorsBefore,
                    "оператор обязан увидеть ошибку сохранения (плашка ошибок KvUiStates)");
                StringAssert.Contains("Настройки не сохранены", KvUiStates.LastError,
                    "сообщение об ошибке обязано быть названо оператору");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (settings != null) UnityEngine.Object.DestroyImmediate(settings);
                SettingsData.Instance = savedInstance;
                try
                {
                    if (Directory.Exists(blockedPath)) Directory.Delete(blockedPath, true);
                }
                catch { /* уборка не должна ломать тест */ }
            }
        }

        /// <summary>
        /// БИТЫЙ JSON: ОТКАТ НА ДЕФОЛТЫ БЕЗ ИСКЛЮЧЕНИЯ.
        ///
        /// ЧТО БЫЛО. Чтение файла + `FromJsonOverwrite` без try/catch: обрезанный файл
        /// (запись оборвана при выключении) ронял загрузку исключением, а нечестное применение
        /// оставляло бы в настройках полустарые значения — оператор не видит ни причины, ни того,
        /// что настройки больше его.
        ///
        /// ЧТО ПРОВЕРЯЕТСЯ. Вызов завершается спокойно, все значения откатываются к заводским,
        /// причина уходит в журнал и на плашку ошибок.
        /// </summary>
        [Test]
        public void SettingsMenu_LoadCorruptJson_RollsBackToDefaults_AndReportsError()
        {
            GameObject host = new GameObject("KvFinal_SettingsMenuCorrupt");
            SettingsData savedInstance = SettingsData.Instance;
            SettingsData settings = null;
            string badPath = Path.Combine(Path.GetTempPath(),
                "kv_final_corrupt_" + System.Guid.NewGuid().ToString("N") + ".json");
            try
            {
                settings = ScriptableObject.CreateInstance<SettingsData>();
                SettingsData.Instance = settings;
                settings.robotSpeed = 3.5f;              // НЕ дефолт (дефолт 1) — откат должен быть виден
                settings.targetFPS = 120;                // НЕ дефолт (дефолт 60)

                SettingsMenu menu = host.AddComponent<SettingsMenu>();
                SetPrivateField(menu, "settings", settings);
                File.WriteAllText(badPath, "{\"robotSpeed\": ");  // обрезанный JSON — как при оборванной записи
                SetPrivateField(menu, "saveFilePath", badPath);

                int errorsBefore = KvUiStates.ErrorCount;
                LogAssert.Expect(LogType.Error, new Regex("загрузка настроек не выполнено"));
                Assert.DoesNotThrow(() => menu.LoadSettings(),
                    "битый файл настроек не должен ронять загрузку исключением");
                Assert.AreEqual(1f, settings.robotSpeed, 0.0001f,
                    "после отказа загрузки значения обязаны откатиться к дефолтам, а не остаться " +
                    "полустарыми (робот поехал бы со скоростью, которую оператор не задавал)");
                Assert.AreEqual(60, settings.targetFPS,
                    "откат к дефолтам обязан покрывать все параметры, а не один");
                Assert.Greater(KvUiStates.ErrorCount, errorsBefore,
                    "причина отказа обязана дойти до оператора (плашка ошибок)");
                StringAssert.Contains("Настройки не загружены", KvUiStates.LastError,
                    "сообщение об ошибке обязано быть названо оператору");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (settings != null) UnityEngine.Object.DestroyImmediate(settings);
                SettingsData.Instance = savedInstance;
                try
                {
                    if (File.Exists(badPath)) File.Delete(badPath);
                }
                catch { /* уборка не должна ломать тест */ }
            }
        }

        /// <summary>
        /// ЦЕЛЫЙ ФАЙЛ ГРУЗИТСЯ (страховка валидации): валидный JSON применяется целиком, без
        /// ложных отказов — иначе защита от битого файла заела бы и сломала бы штатную загрузку.
        /// Ошибок в журнале и в плашке быть не должно.
        /// </summary>
        [Test]
        public void SettingsMenu_LoadValidJson_AppliesValuesWithoutErrors()
        {
            GameObject host = new GameObject("KvFinal_SettingsMenuValid");
            SettingsData savedInstance = SettingsData.Instance;
            SettingsData settings = null;
            string goodPath = Path.Combine(Path.GetTempPath(),
                "kv_final_valid_" + System.Guid.NewGuid().ToString("N") + ".json");
            try
            {
                settings = ScriptableObject.CreateInstance<SettingsData>();
                SettingsData.Instance = settings;        // источник настроек уже занят — пробный объект не перехватит

                var expected = ScriptableObject.CreateInstance<SettingsData>();
                expected.robotSpeed = 0.25f;
                expected.language = "en";
                File.WriteAllText(goodPath, JsonUtility.ToJson(expected));
                UnityEngine.Object.DestroyImmediate(expected);

                SettingsMenu menu = host.AddComponent<SettingsMenu>();
                SetPrivateField(menu, "settings", settings);
                SetPrivateField(menu, "saveFilePath", goodPath);

                string lastErrorBefore = KvUiStates.LastError;
                int errorsBefore = KvUiStates.ErrorCount;
                Assert.DoesNotThrow(() => menu.LoadSettings(), "валидный файл обязан грузиться");
                Assert.AreEqual(0.25f, settings.robotSpeed, 0.0001f, "значение из файла не применилось");
                Assert.AreEqual("en", settings.language, "строковое значение из файла не применилось");
                Assert.AreEqual(errorsBefore, KvUiStates.ErrorCount,
                    "штатная загрузка не должна сообщать об ошибке");
                Assert.AreEqual(lastErrorBefore, KvUiStates.LastError,
                    "штатная загрузка не должна трогать плашку ошибок");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(host);
                if (settings != null) UnityEngine.Object.DestroyImmediate(settings);
                SettingsData.Instance = savedInstance;
                try
                {
                    if (File.Exists(goodPath)) File.Delete(goodPath);
                }
                catch { /* уборка не должна ломать тест */ }
            }
        }
    }
}

#pragma warning restore 0618
