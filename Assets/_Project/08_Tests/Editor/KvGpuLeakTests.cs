// ================================================================================================
//  KvGpuLeakTests.cs — EditMode-ТЕСТЫ пула «GPU-утечки» (созданный кодом нативный ресурс
//  никто не уничтожал).
//
//  ОТКУДА ЗАДАЧА. Аудит нашёл пять мест, где Texture2D / Material / Mesh / GameObject-шаблон,
//  созданные кодом, не освобождались: сборщик мусора C# такие объекты не видит, память растёт
//  незаметно, и на шлеме приложение убивает система без единой ошибки в журнале. Пул закрывает:
//    1) KvMiniPlot (Features/KvPayloadCalculator.cs) — процедурная текстура графика;
//    2) KvEnvironmentStudio (Features/KvSceneStudio.cs) — 4 материала пресета окружения;
//    3) KvHandTrackingService / KvEyeTrackingService (Features/KvXrInput.cs) — корни,
//       шаблоны (DontDestroyOnLoad) и материалы скелета/фиксаций/маски;
//    4) TrajectoryTube (Trajectory/TrajectoryTube.cs) — меш + 3 материала «колбаски»
//       (закрыто раньше, карточка P2-9 — здесь закреплено поведением, а не чтением исходника);
//    5) WorkspaceVisualizer (Trajectory/WorkspaceVisualizer.cs) — меши FinishMesh в зоне
//       достижимости.
//
//  КАК ПРОВЕРЯЕТСЯ — ЧЁРНЫЙ ЯЩИК. Ресурс создаётся, считаются объекты с нужным именем через
//  Resources.FindObjectsOfTypeAll (нативные объекты видны там даже скрытые), после Dispose или
//  пересборки счётчик обязан вернуться к исходному значению. Ни одного чтения исходников
//  (храповик P4-3), ни одного PlayerPrefs, кроме косвенного чтения внутри вкладки.
//
//  ПОЧЕМУ ГРАФИКА ПОДНИМАЕТСЯ ПРИНУДИТЕЛЬНО. Гейт гоняет EditMode в `-nographics`, где
//  KvGraphics.Available == false и показ НЕ строится — путь создания ресурсов недостижим.
//  Тест поднимает кэш проверки на true (поле `probed`), чтобы пройти охрану, и возвращает
//  честное состояние через KvGraphics.Reset() в TearDown.
//
//  ПОЧЕМУ Destroy ЗАМЕНЁН НА DestroyImmediate В РЕДАКТОРЕ. В EditMode `Object.Destroy` даёт
//  ошибку лога («Destroy may not be called from edit mode»), которую NUnit читает как провал,
//  поэтому весь пул использует пару `isPlaying ? Destroy : DestroyImmediate`. Ровно поэтому
//  и шаблоны DontDestroyOnLoad охранены флагом isPlaying: в EditMode этот вызов бросает
//  InvalidOperationException («can only be used in play mode»).
// ================================================================================================

using System.Collections.Generic;
using KazistovVv.Core;
using KazistovVvFeatures;
using NUnit.Framework;
using TrajectoryCore;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace KazistovVvTests
{
    /// <summary>Пул «GPU-утечки»: после Dispose/пересборки нативный ресурс уничтожен.</summary>
    [Category(KvTestCategories.Fast)]
    public class KvGpuLeakTests
    {
        /// <summary>Корни сцены ДО теста: созданное тестом не должно остаться в сцене.</summary>
        private readonly List<GameObject> rootsBefore = new List<GameObject>();

        [SetUp]
        public void SetUp()
        {
            rootsBefore.Clear();
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
                rootsBefore.Add(root);
        }

        /// <summary>Пустая сцена + честный кэш проверки графики после каждого теста.</summary>
        [TearDown]
        public void TearDown()
        {
            foreach (GameObject root in SceneManager.GetActiveScene().GetRootGameObjects())
            {
                if (rootsBefore.Contains(root)) continue;
                if (root == null) continue;
                if (root.name.StartsWith("[", System.StringComparison.Ordinal)) continue;
                UnityEngine.Object.DestroyImmediate(root);
            }
            KvGraphics.Reset();
        }

        // ------------------------------------------------------------------ вспомогательное

        /// <summary>Сколько живых объектов с точным именем (считаются и скрытые).</summary>
        /// <summary>
        /// EditMode НЕ вызывает OnDestroy/OnDisable при DestroyImmediate (доказано пробой 08.12.2026)
        /// — зовём Unity-коллбэк напрямую. В PlayMode его зовёт Unity по этому же имени; GetMethod
        /// заодно гарантирует, что метод существует под именем Unity-коллбэка.
        /// </summary>
        private static void InvokeUnityCallback(object target, string method)
        {
            Assert.IsNotNull(target, "объект для коллбэка " + method + " должен существовать");
            var mi = target.GetType().GetMethod(method,
                System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic);
            Assert.IsNotNull(mi, "коллбэк " + method + " должен существовать — его зовёт Unity в PlayMode");
            mi.Invoke(target, null);
        }

        private static int CountNamed<T>(string name) where T : UnityEngine.Object
        {
            int count = 0;
            foreach (T o in Resources.FindObjectsOfTypeAll<T>())
                if (o != null && o.name == name) count++;
            return count;
        }

        /// <summary>
        /// Поднять кэш KvGraphics.Available на true: в пакетном `-nographics` графики нет, а весь
        /// показ (текстуры графика окружения, скелет рук, точки фиксации) строится только при ней.
        /// Кэш возвращается в честное состояние через KvGraphics.Reset() в TearDown.
        /// </summary>
        private static void ForceGraphicsAvailable()
        {
            System.Reflection.FieldInfo probe = typeof(KvGraphics).GetField("probed",
                System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static);
            Assert.IsNotNull(probe, "кэш проверки графики не найден — тест устарел");
            probe.SetValue(null, 1);
        }

        // ============================================================ 1. KvMiniPlot (текстура)

        /// <summary>
        /// ТЕКСТУРА ГРАФИКА ОСВОБОЖДАЕТСЯ И ПО Dispose, И ПО УНИЧТОЖЕНИЮ GameObject.
        /// Процедурная текстура — нативный растровый буфер: без Dispose каждая пересборка
        /// вкладки оставляла бы в памяти буфер 420×150 навсегда.
        /// </summary>
        [Test]
        public void KvMiniPlot_DisposeAndDestroy_FreesProceduralTexture()
        {
            var parent = new GameObject("KvGpuLeakTests_PlotParent", typeof(RectTransform));
            try
            {
                int before = CountNamed<Texture2D>("KvMiniPlot_PayloadPlot");
                KvMiniPlot plot = KvMiniPlot.Create(parent.GetComponent<RectTransform>(),
                    "PayloadPlot", 120f, 60f);
                Texture2D texture = plot.Texture;
                Assert.IsNotNull(texture, "график создал процедурную текстуру");
                Assert.AreEqual(before + 1, CountNamed<Texture2D>("KvMiniPlot_PayloadPlot"),
                    "текстура создана и опознаётся по имени");

                // --- путь 1: явный Dispose (его зовёт пересборка вкладки).
                plot.Dispose();
                Assert.IsTrue(texture == null, "текстура уничтожена сразу после Dispose");
                Assert.AreEqual(before, CountNamed<Texture2D>("KvMiniPlot_PayloadPlot"),
                    "после Dispose не осталось ни одной текстуры графика");

                // --- путь 2: уничтожение GameObject (закрытие вкладки/окна) зовёт OnDestroy.
                KvMiniPlot second = KvMiniPlot.Create(parent.GetComponent<RectTransform>(),
                    "PayloadPlot", 120f, 60f);
                Texture2D secondTexture = second.Texture;
                Assert.IsNotNull(secondTexture, "второй график построил свою текстуру");

                InvokeUnityCallback(second, "OnDestroy");   // EditMode не зовёт коллбэки (проба) — зовём сами
                UnityEngine.Object.DestroyImmediate(second.gameObject);
                Assert.IsTrue(secondTexture == null, "OnDestroy освободил текстуру");
                Assert.AreEqual(before, CountNamed<Texture2D>("KvMiniPlot_PayloadPlot"),
                    "уничтожение GameObject не оставило текстуру в памяти");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(parent);
            }
        }

        /// <summary>
        /// ПЕРЕСБОРКА ВКЛАДКИ освобождает текстуру ПРЕЖНЕГО графика, не дожидаясь уничтожения
        /// его GameObject (окно уничтожает детей отложенно — в редакторе это вообще отложено
        /// надолго, и текстура висела бы между пересборками).
        /// </summary>
        [Test]
        public void PayloadTab_Rebuild_FreesPreviousPlotTexture()
        {
            var content = new GameObject("KvGpuLeakTests_TabContent", typeof(RectTransform));
            try
            {
                var kit = new KvTabKit((RectTransform)content.transform);
                var tab = new KvPayloadTab(new KvPayloadCalculator());

                tab.Build(kit);
                KvMiniPlot first = content.GetComponentInChildren<KvMiniPlot>(true);
                Assert.IsNotNull(first, "вкладка построила график");
                Texture2D firstTexture = first.Texture;
                Assert.IsNotNull(firstTexture, "у первого графика есть текстура");

                tab.Build(kit);
                KvMiniPlot[] plots = content.GetComponentsInChildren<KvMiniPlot>(true);
                Assert.AreEqual(2, plots.Length,
                    "старый объект графика ещё жив (окно уничтожает его позже) — утечку обязан закрыть Dispose");

                Assert.IsTrue(firstTexture == null,
                    "пересборка вкладки обязана освободить текстуру прежнего графика");

                int alive = 0;
                foreach (KvMiniPlot p in plots)
                    if (p.Texture != null) alive++;
                Assert.AreEqual(1, alive, "текстуру имеет только ВСТРОЕННЫЙ график");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(content);
            }
        }

        // ================================================ 2. KvEnvironmentStudio (материалы)

        /// <summary>
        /// МАТЕРИАЛЫ ПРЕСЕТА: кэш по ключу + уничтожение старых.
        ///   • первая сборка создаёт четыре материала («Окружение_Пол» и т.д.);
        ///   • смена пресета СТАРЫЕ материалы уничтожает (иначе каждый переключатель копил бы
        ///     по четыре нативных материала);
        ///   • повторная пересборка того же ключа берёт материалы из кэша — новых не появляется;
        ///   • Dispose освобождает и корень, и материалы.
        /// </summary>
        [Test]
        public void EnvironmentStudio_Rebuild_CachesMaterialsAndDestroysOldPresetOnes()
        {
            ForceGraphicsAvailable();
            var studio = new KvEnvironmentStudio();
            try
            {
                int before = CountNamed<Material>("Окружение_Пол");
                studio.SetVisible(true);   // первая сборка: четыре материала пресета «Ангар»

                Assert.AreEqual(before + 1, CountNamed<Material>("Окружение_Пол"),
                    "материал пола первой сборки создан");
                Assert.AreEqual(before + 1, CountNamed<Material>("Окружение_Разметка"),
                    "материал разметки первой сборки создан");
                Assert.AreEqual(before + 1, CountNamed<Material>("Окружение_Стены"),
                    "материал стен первой сборки создан");

                studio.SetPreset(1);        // чужой ключ: старые материалы уничтожены, созданы новые
                Assert.AreEqual(before + 1, CountNamed<Material>("Окружение_Пол"),
                    "после смены пресета материалов пола не прибавилось — старые уничтожены");
                Assert.AreEqual(before + 1, CountNamed<Material>("Окружение_Потолок"),
                    "материал потолка: старый уничтожен, новый создан");

                studio.SetPreset(1);        // тот же ключ ещё раз: кэш, новых материалов нет
                Assert.AreEqual(before + 1, CountNamed<Material>("Окружение_Пол"),
                    "повторная пересборка того же пресета переиспользует кэш материалов");
                Assert.AreEqual(before + 1, CountNamed<Material>("Окружение_Стены"),
                    "кэш по ключу касается всех четырёх материалов");

                studio.Dispose();
                Assert.AreEqual(before, CountNamed<Material>("Окружение_Пол"),
                    "Dispose уничтожил материалы");
                Assert.AreEqual(before, CountNamed<Material>("Окружение_Разметка"),
                    "Dispose уничтожил материалы разметки");
                Assert.AreEqual(0, studio.ObjectCount, "Dispose уничтожил корень помещения");
            }
            finally
            {
                studio.Dispose();
                KvGraphics.Reset();
            }
        }

        // ====================================== 3. KvHandTrackingService (скелет рук)

        /// <summary>
        /// СКЕЛЕТ РУК: корень, шаблон-сфера и 24 материала (12 суставов + 12 костей) создаются
        /// при показе и обязаны быть уничтожены Dispose'ом — иначе каждый пересозданный сервис
        /// оставлял бы в памяти шлема десятки нативных материалов навсегда.
        /// </summary>
        [Test]
        public void HandTrackingService_Dispose_FreesRootTemplateAndMaterials()
        {
            ForceGraphicsAvailable();
            var service = new KvHandTrackingService();
            try
            {
                int rootsBeforeCount = CountNamed<GameObject>("ОтслеживаниеРук");
                int jointsBefore = CountNamed<Material>("Материал_сустава");
                int bonesBefore = CountNamed<Material>("Материал_кости");
                int spheresBefore = CountNamed<GameObject>("Sphere");

                service.SetVisible(true);
                service.SetEnabled(true);
                service.Tick(0.1f);   // UpdateVisuals → EnsureVisuals: путь создания ресурсов

                Assert.AreEqual(rootsBeforeCount + 1, CountNamed<GameObject>("ОтслеживаниеРук"),
                    "корень скелета рук создан");
                Assert.AreEqual(jointsBefore + 12, CountNamed<Material>("Материал_сустава"),
                    "12 материалов суставов (2 руки × 6 суставов)");
                Assert.AreEqual(bonesBefore + 12, CountNamed<Material>("Материал_кости"),
                    "12 материалов костей (2 руки × 6 пар костей)");
                Assert.AreEqual(spheresBefore + 1, CountNamed<GameObject>("Sphere"),
                    "шаблон-сфера создана");

                service.Dispose();

                Assert.AreEqual(rootsBeforeCount, CountNamed<GameObject>("ОтслеживаниеРук"),
                    "корень уничтожен");
                Assert.AreEqual(jointsBefore, CountNamed<Material>("Материал_сустава"),
                    "материалы суставов уничтожены");
                Assert.AreEqual(bonesBefore, CountNamed<Material>("Материал_кости"),
                    "материалы костей уничтожены");
                Assert.AreEqual(spheresBefore, CountNamed<GameObject>("Sphere"),
                    "шаблон-сфера уничтожена — в EditMode она больше не «вечная»");
            }
            finally
            {
                service.Dispose();
                KvGraphics.Reset();
            }
        }

        // ==================================== 4. KvEyeTrackingService (точки взгляда, маска)

        /// <summary>
        /// ВЗГЛЯД: корни точек фиксации и маски, шаблон-сфера и два материала создаются при
        /// включении маски и обязаны быть уничтожены Dispose'ом.
        /// </summary>
        [Test]
        public void EyeTrackingService_Dispose_FreesRootsTemplateAndMaterials()
        {
            ForceGraphicsAvailable();
            var service = new KvEyeTrackingService();
            try
            {
                int fixRootsBefore = CountNamed<GameObject>("ТочкиФиксации");
                int maskRootsBefore = CountNamed<GameObject>("МаскаПериферии");
                int fixMatsBefore = CountNamed<Material>("Материал_фиксации");
                int maskMatsBefore = CountNamed<Material>("Материал_маски_периферии");
                int spheresBefore = CountNamed<GameObject>("Sphere");

                service.SetMask(true);   // EnsureMask → EnsureFixationVisuals: всё создаётся

                Assert.AreEqual(fixRootsBefore + 1, CountNamed<GameObject>("ТочкиФиксации"),
                    "корень точек фиксации создан");
                Assert.AreEqual(maskRootsBefore + 1, CountNamed<GameObject>("МаскаПериферии"),
                    "корень маски периферии создан");
                Assert.AreEqual(fixMatsBefore + 1, CountNamed<Material>("Материал_фиксации"),
                    "материал шаров фиксации создан");
                Assert.AreEqual(maskMatsBefore + 1, CountNamed<Material>("Материал_маски_периферии"),
                    "материал маски создан");
                Assert.AreEqual(spheresBefore + 1, CountNamed<GameObject>("Sphere"),
                    "шаблон-сфера фиксаций создан");

                service.Dispose();

                Assert.AreEqual(fixRootsBefore, CountNamed<GameObject>("ТочкиФиксации"),
                    "корень точек фиксации уничтожен");
                Assert.AreEqual(maskRootsBefore, CountNamed<GameObject>("МаскаПериферии"),
                    "корень маски уничтожен");
                Assert.AreEqual(fixMatsBefore, CountNamed<Material>("Материал_фиксации"),
                    "материал фиксаций уничтожен");
                Assert.AreEqual(maskMatsBefore, CountNamed<Material>("Материал_маски_периферии"),
                    "материал маски уничтожен");
                Assert.AreEqual(spheresBefore, CountNamed<GameObject>("Sphere"),
                    "шаблон-сфера уничтожена");
            }
            finally
            {
                service.Dispose();
                KvGraphics.Reset();
            }
        }

        // ============================================ 6б. WorkspaceVisualizer (кольца суставов)

        /// <summary>
        /// КОЛЬЦА СУСТАВОВ (позиция 1 вердикта 08.12): BuildRings создаёт Mesh (BuildAnnulusMesh)
        /// на каждый сустав, а DestroyRings снимал только материалы и GameObject — меш кольца
        /// переживал пересборку и утекал при каждой смене робота. Пересборка и уничтожение
        /// обязаны убивать меши колец.
        /// </summary>
        [Test]
        public void WorkspaceVisualizer_RebuildAndDestroy_FreesJointRingMeshes()
        {
            int before = CountNamed<Mesh>("WorkspaceAnnulus");
            RobotController robot = KvRobotSpawner.Create(KvRobotCatalog.Default,
                Vector3.zero, 0f);
            Assert.IsNotNull(robot, "робот не создался — кольца строить нечего, тест бесполезен");
            GameObject vizGo = new GameObject("KvGpuLeakTests_Rings");
            try
            {
                var viz = vizGo.AddComponent<WorkspaceVisualizer>();
                viz.Bind(robot);                    // DestroyRings + BuildRings по роботу
                int built = CountNamed<Mesh>("WorkspaceAnnulus");
                Assert.Greater(built, before, "кольца суставов построены — меши созданы");

                viz.RebuildJointLimits();           // смена робота = пересборка колец
                Assert.AreEqual(built, CountNamed<Mesh>("WorkspaceAnnulus"),
                    "пересборка колец не копит меши (старые обязаны уходить)");
                viz.RebuildJointLimits();
                Assert.AreEqual(built, CountNamed<Mesh>("WorkspaceAnnulus"),
                    "повторная пересборка не копит меши");

                InvokeUnityCallback(viz, "OnDestroy");   // EditMode не зовёт коллбэки — зовём сами
                UnityEngine.Object.DestroyImmediate(vizGo);
                vizGo = null;
                Assert.AreEqual(before, CountNamed<Mesh>("WorkspaceAnnulus"),
                    "уничтожение визуализатора освободило меши колец суставов");
            }
            finally
            {
                if (vizGo != null) UnityEngine.Object.DestroyImmediate(vizGo);
                if (robot != null) UnityEngine.Object.DestroyImmediate(robot.gameObject);
            }
        }

        // ==================================================== 5. TrajectoryTube (меш + 3 материала)

        /// <summary>
        /// «КОЛБАСКА»: HideTrajectories уничтожает GameObject кандидата — OnDestroy обязан
        /// освободить procedural Mesh и три материала (линия, пунктир, труба). Требование
        /// пула закреплено ПОВЕДЕНИЕМ: ресурсы живы до уничтожения и уходят вместе с ним.
        /// </summary>
        [Test]
        public void TrajectoryTube_DestroyedView_FreesMeshAndThreeMaterials()
        {
            int meshBefore = CountNamed<Mesh>("TrajectoryTube");
            int lineBefore = CountNamed<Material>("Материал_линии_траектории");
            int dashBefore = CountNamed<Material>("Материал_пунктира");
            int tubeBefore = CountNamed<Material>("Материал_трубы");

            GameObject go = new GameObject("KvGpuLeakTests_Tube");
            try
            {
                var tube = go.AddComponent<TrajectoryTube>();
                tube.Build(new Vector3[]
                {
                    Vector3.zero, Vector3.right, Vector3.right + Vector3.up
                }, new Color(1f, 0.45f, 0.03f));

                Assert.AreEqual(meshBefore + 1, CountNamed<Mesh>("TrajectoryTube"),
                    "процедурный меш трубы создан");
                Assert.AreEqual(lineBefore + 1, CountNamed<Material>("Материал_линии_траектории"),
                    "материал линии создан");
                Assert.AreEqual(dashBefore + 1, CountNamed<Material>("Материал_пунктира"),
                    "материал пунктира создан");
                Assert.AreEqual(tubeBefore + 1, CountNamed<Material>("Материал_трубы"),
                    "материал трубы создан");

                // HideTrajectories делает ровно это: Object.Destroy(view.gameObject).
                InvokeUnityCallback(tube, "OnDestroy");   // EditMode не зовёт коллбэки (проба) — зовём сами
                UnityEngine.Object.DestroyImmediate(go);
                go = null;

                Assert.AreEqual(meshBefore, CountNamed<Mesh>("TrajectoryTube"),
                    "меш уничтожен вместе с «колбаской»");
                Assert.AreEqual(lineBefore, CountNamed<Material>("Материал_линии_траектории"),
                    "материал линии уничтожен");
                Assert.AreEqual(dashBefore, CountNamed<Material>("Материал_пунктира"),
                    "материал пунктира уничтожен");
                Assert.AreEqual(tubeBefore, CountNamed<Material>("Материал_трубы"),
                    "материал трубы уничтожен");
            }
            finally
            {
                if (go != null) UnityEngine.Object.DestroyImmediate(go);
            }
        }

        // ================================================ 6. WorkspaceVisualizer (меши зоны)

        /// <summary>
        /// ЗОНА ДОСТИЖИМОСТИ: FinishMesh создаёт меши (Dome/Annulus/Wall), а уничтожение корня
        /// зоны их НЕ освобождает. Пересборка и уничтожение визуализатора обязаны убивать меши —
        /// иначе каждая смена конфигурации робота копила бы в памяти по три-четыре меша.
        /// </summary>
        [Test]
        public void WorkspaceVisualizer_RebuildAndDestroy_FreesZoneMeshes()
        {
            int domeBefore = CountNamed<Mesh>("WorkspaceDome");
            int annulusBefore = CountNamed<Mesh>("WorkspaceAnnulus");
            int wallBefore = CountNamed<Mesh>("WorkspaceWall");

            RobotController robot = KvRobotSpawner.Create(KvRobotCatalog.Default,
                Vector3.zero, 0f);
            Assert.IsNotNull(robot, "робот не создался — зону строить нечего, тест бесполезен");

            GameObject vizGo = new GameObject("KvGpuLeakTests_Visualizer");
            try
            {
                var viz = vizGo.AddComponent<WorkspaceVisualizer>();
                viz.SetWorkspaceVisible(true);   // BuildZones по роботу сцены
                Assert.Greater(viz.ZoneCount, 0, "зона достижимости построена");

                int domeBuilt = CountNamed<Mesh>("WorkspaceDome");
                Assert.Greater(domeBuilt, domeBefore, "меш купола зоны создан");
                int zoneMatsBuilt = CountNamed<Material>("Материал_зоны");
                Assert.Greater(zoneMatsBuilt, 0, "материалы зоны созданы");

                viz.RebuildWorkspace();   // DestroyZones + BuildZones
                Assert.AreEqual(domeBuilt, CountNamed<Mesh>("WorkspaceDome"),
                    "после пересборки число мешей не выросло — старые уничтожены");
                Assert.AreEqual(zoneMatsBuilt, CountNamed<Material>("Материал_зоны"),
                    "после пересборки число материалов зоны не выросло — старые уничтожены");

                viz.RebuildWorkspace();   // ещё одна пересборка — счётчик всё ещё не растёт
                Assert.AreEqual(domeBuilt, CountNamed<Mesh>("WorkspaceDome"),
                    "повторные пересборки не копят меши");
                Assert.AreEqual(zoneMatsBuilt, CountNamed<Material>("Материал_зоны"),
                    "повторные пересборки не копят материалы");

                InvokeUnityCallback(viz, "OnDestroy");   // EditMode не зовёт коллбэки (проба) — зовём сами
                UnityEngine.Object.DestroyImmediate(vizGo);
                vizGo = null;

                Assert.AreEqual(domeBefore, CountNamed<Mesh>("WorkspaceDome"),
                    "уничтожение визуализатора освободило меши купола");
                Assert.AreEqual(annulusBefore, CountNamed<Mesh>("WorkspaceAnnulus"),
                    "уничтожение визуализатора освободило меши колец");
                Assert.AreEqual(wallBefore, CountNamed<Mesh>("WorkspaceWall"),
                    "уничтожение визуализатора освободило меши стен");
            }
            finally
            {
                if (vizGo != null) UnityEngine.Object.DestroyImmediate(vizGo);
                if (robot != null) UnityEngine.Object.DestroyImmediate(robot.gameObject);
            }
        }
    }
}
