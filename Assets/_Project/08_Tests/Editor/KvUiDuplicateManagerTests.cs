// ================================================================================================
//  KvUiDuplicateManagerTests.cs — EditMode-тесты пула «UI-дубликат» (2 блокера в
//  KazistovVvUIManager: Awake и OnDestroy).
//
//  БЛОКЕР 1 (Awake). Проверка дубликата по ЧИСЛУ найденных менеджеров уничтожала ОБА: каждый
//  в своём Awake видел «нас двое» и гасил себя, интерфейс не собирался вообще — без единой
//  ошибки в консоли. Лечено глобальным синглтоном (`Instance != null && Instance != this` →
//  `Destroy(gameObject); return;`) ещё 12.11.2026; здесь оно закрепляется ПОВЕДЕНИЕМ: с двумя
//  менеджерами оболочка строится РОВНО ОДИН раз и переживает смерть дубликата.
//
//  БЛОКЕР 2 (OnDestroy). `KvCommands.Clear()` стоял в OnDestroy БЕЗУСЛОВНО: отложенный `Destroy`
//  дубликата приходится ПОСЛЕ того, как владелец уже собрал оболочки и зарегистрировал команды, —
//  смерть дубликата сносила ЖИВОЙ реестр владельца, и кнопки становились «мёртвыми» (пустой
//  реестр). Лечено веткой владельца: статическая очистка вынесена в `ClearSharedStatics()` и
//  выполняется только при `Instance == this`. Здесь — реестр обязан пережить уничтожение
//  НЕ-владельца.
//
//  ЧЕМ ПРОВЕРЯЕТСЯ. ТОЛЬКО ПОВЕДЕНИЕМ живого кода: `Awake`/`BuildShell` вызываются отражением
//  (в EditMode Unity не гарантирует ни `Start`, ни повторный `Awake` — приём из KvLeafWave4),
//  уничтожение идёт штатным `OnDestroy` через `DestroyImmediate` (отложенный `Destroy` в
//  редакторе не срабатывает: «Destroy may not be called from edit mode»). Реестр читается через
//  живые API `KvCommands.All` / `Get`. Тексты исходников файлы тестов НЕ читают (P4-3). Ни один
//  тест не открывает сцену и не запускает игру.
//
//  ЧИСКА. `TearDown` снимает хосты под подавлением ошибок лога, возвращает снимок реестра
//  команд, гасит подписку темы, обнуляет синглтон и восстанавливает флаг лога — даже когда тест
//  упал.
// ================================================================================================

using System;
using System.Collections.Generic;
using System.Reflection;
using KazistovVvUI;
using NUnit.Framework;
using UnityEngine;
using UnityEngine.TestTools;

namespace KazistovVvTests
{
    /// <summary>
    /// Пул «UI-дубликат»: один интерфейс на сцену, живой реестр команд, смерть не-владельца
    /// безвредна для владельца.
    /// </summary>
    [Category(KvTestCategories.Fast)]
    public class KvUiDuplicateManagerTests
    {
        // ------------------------------------------------------------------ инфраструктура

        /// <summary>Хосты, созданные тестом: снимаются в TearDown независимо от исхода.</summary>
        private readonly List<GameObject> hosts = new List<GameObject>();

        /// <summary>Было ли игнорирование ошибок лога до теста (возвращается в TearDown).</summary>
        private bool ignoreLogsWas;

        /// <summary>СНИМОК РЕЕСТРА КОМАНД ДО теста (общий статик — вернуть как был).</summary>
        private static List<KvCommand> registrySnapshot;

        [SetUp]
        public void SetUp()
        {
            ignoreLogsWas = LogAssert.ignoreFailingMessages;

            // ЧИСТЫЙ СИНГЛТОН: живой менеджер от чужой фикстуры сделал бы нашего кандидата
            // «дубликатом» ещё до первого утверждения.
            ResetInstance();

            if (registrySnapshot == null)
            {
                registrySnapshot = new List<KvCommand>();
                foreach (KvCommand command in KvCommands.All) registrySnapshot.Add(command);
            }
        }

        [TearDown]
        public void TearDown()
        {
            // СНЯТИЕ ХОСТОВ ПОД ПОДАВЛЕНИЕМ ОШИБОК: `OnDestroy` владельца зовёт `Destroy(...)`
            // копий материалов, а в EditMode это ошибка «Destroy may not be called from edit
            // mode» — NUnit читал бы её как провал, хотя ломания нет (тот же приём, что в
            // KvLeafWave5). Утверждения в тестах идут УЖЕ БЕЗ подавления.
            Quietly(delegate
            {
                foreach (GameObject host in hosts)
                    if (host != null) UnityEngine.Object.DestroyImmediate(host);
            });
            hosts.Clear();

            ResetInstance();

            // Реестр команд возвращаем к снимку ДО теста: без восстановления следующая фикстура
            // увидела бы пустой реестр (общий статик).
            if (registrySnapshot != null)
            {
                KvCommands.Clear();
                foreach (KvCommand command in registrySnapshot) KvCommands.Register(command);
                registrySnapshot = null;
            }

            ClearStaticEvent(typeof(KvTheme), "Changed");
            LogAssert.ignoreFailingMessages = ignoreLogsWas;
        }

        // ==================================================== блокер 1: два менеджера в сцене

        /// <summary>
        /// ДВА МЕНЕДЖЕРА: ИНТЕРФЕЙС СТРОИТСЯ РОВНО ОДИН РАЗ И ПЕРЕЖИВАЕТ СМЕРТЬ ДУБЛИКАТА.
        ///
        /// ДЕФЕКТЫ, КОТОРЫЕ ЭТО ЛОВИТ. (1) Проверка дубликата по числу найденных менеджеров:
        /// при двух каждый видел «нас двое» и гасил СЕБЯ — интерфейс не собирался вообще, без
        /// ошибки. (2) Смерть дубликата сносила реестр команд владельца (см. второй тест) —
        /// после таких смертей экран оставался без единой живой кнопки.
        ///
        /// ЧТО ДОКАЗЫВАЕТСЯ ПОВЕДЕНИЕМ. Владелец собрал оболочку штатным `BuildShell`; дубликат
        /// уничтожен его же штатным `OnDestroy`; после этого синглтон, дерево и ЧИСЛО ОБОЛОЧЕК
        /// остались владельческими, а реестр команд — нетронутым.
        /// </summary>
        [Test]
        public void TwoManagers_ShellBuiltOnce_AndRegistrySurvivesDuplicate()
        {
            KazistovVvUIManager owner = NewOwner("owner");

            // ОБОЛОЧКА ВЛАДЕЛЬЦА — штатным приватным `BuildShell` (в EditMode `Start` не идёт).
            Quietly(delegate { InvokeNonPublic(owner, "BuildShell", "оболочка владельца"); });
            int built = KvCommands.All.Count;
            Assert.Greater(built, 0,
                "BuildShell не зарегистрировал ни одной команды — реестр пуст ДО дубликата");
            Assert.IsNotNull(owner.Tree, "оболочка владельца не собралась — сравнивать нечего");

            KazistovVvUIManager duplicate = NewDuplicate("dup");

            // ОБОЛОЧКА СТРОИТСЯ ОДИН РАЗ: даёт её только владелец — дубликату `BuildShell` не
            // зовут (в штатном кадре его `Awake` гасит себя до какого-либо строительства).
            int shellsBefore = CountShells(owner) + CountShells(duplicate);
            Assert.AreEqual(1, shellsBefore,
                "оболочек должно быть ровно одна (у владельца), а найдено " + shellsBefore);

            // СМЕРТЬ ДУБЛИКАТА — его же штатным `OnDestroy`: отложенный `Destroy` в EditMode не
            // срабатывает («Destroy may not be called from edit mode»), поэтому снимаем сразу.
            GameObject duplicateHost = duplicate.gameObject;
            // ЛОЖНАЯ ЗЕЛЁНАЯ (вердикт 08.12): DestroyImmediate в EditMode НЕ зовёт OnDestroy
            // (проверено пробой) — тело OnDestroy не исполнялось, и «возврат безусловного
            // KvCommands.Clear()» остался бы незамеченным. Зовём штатный OnDestroy ЯВНО
            // (в PlayMode его зовёт Unity); InvokeNonPublic заодно проверяет существование метода.
            InvokeNonPublic(duplicate, "OnDestroy", "штатный OnDestroy дубликата");
            Quietly(delegate { UnityEngine.Object.DestroyImmediate(duplicateHost); });

            Assert.IsTrue(duplicate == null,
                "дубликат пережил DestroyImmediate — OnDestroy не проверить");
            Assert.AreSame(owner, KazistovVvUIManager.Instance,
                "после смерти дубликата Instance не тот, кто собирал интерфейс");
            Assert.IsNotNull(owner.Tree, "интерфейс владельца погиб вместе с дубликатом");
            int shellsAfter = CountShells(owner);
            Assert.AreEqual(1, shellsAfter,
                "после смерти дубликата оболочка должна остаться РОВНО ОДНА, а их " + shellsAfter);
            Assert.AreEqual(built, KvCommands.All.Count,
                "уничтожение дубликата изменило реестр команд: " + built + " → " +
                KvCommands.All.Count);
        }

        // ================================================ блокер 2: OnDestroy не-владельца

        /// <summary>
        /// УНИЧТОЖЕНИЕ НЕ-ВЛАДЕЛЬЦА НЕ ОЧИЩАЕТ KvCommands.
        ///
        /// ДЕФЕКТ. `OnDestroy` безусловно звал `KvCommands.Clear()`: уничтоженный дубликат сносил
        /// общий реестр ЖИВОГО менеджера — кнопки владельца становились «мёртвыми» (пустой
        /// реестр), хотя сам интерфейс оставался на экране.
        ///
        /// ЧТО ДОКАЗЫВАЕТСЯ. Владелец занимает синглтон; в реестре — пробная команда; дубликат
        /// (его `Awake` гасит себя) уничтожен штатным `OnDestroy`; после этого пробная команда
        /// на месте и по счётчику `All`, и по id через `Get`.
        /// </summary>
        [Test]
        public void DestroyingNonOwner_DoesNotClearKvCommands()
        {
            KazistovVvUIManager owner = NewOwner("owner");

            KvCommands.Clear();
            KvCommand probe = KvCommands.Register("kv.duplicate.probe", "Проба дубликата",
                "команда, которой обязан пережить смерть не-владельца", "", "", null);
            try
            {
            Assert.IsNotNull(probe, "пробную команду не удалось зарегистрировать");
            Assert.AreEqual(1, KvCommands.All.Count,
                "реестр должен начаться с одной пробной команды");

            KazistovVvUIManager duplicate = NewDuplicate("dup");
            // ЛОЖНАЯ ЗЕЛЁНАЯ (вердикт 08.12): тело OnDestroy обязано ИСПОЛНИТЬСЯ, иначе
            // безусловный Clear() в нём тест бы не заметил. Зовём штатный OnDestroy ЯВНО.
            InvokeNonPublic(duplicate, "OnDestroy", "штатный OnDestroy дубликата");
            Quietly(delegate { UnityEngine.Object.DestroyImmediate(duplicate.gameObject); });

            Assert.IsTrue(duplicate == null, "дубликат не уничтожился — OnDestroy не проверить");
            Assert.AreSame(owner, KazistovVvUIManager.Instance,
                "смерть не-владельца отобрала синглтон у владельца");
            Assert.AreEqual(1, KvCommands.All.Count,
                "уничтожение НЕ-владельца очистило реестр команд владельца (стало " +
                KvCommands.All.Count + ", ожидалась 1)");
            Assert.IsNotNull(KvCommands.Get("kv.duplicate.probe"),
                "пробная команда пропала из реестра после смерти не-владельца");
            }
            finally
            {
                // ИЗОЛЯЦИЯ (08.12): пробная команда не должна жить в глобальном реестре после
                // теста — иначе её видят последующие фикстуры (KvXrMenuCoverageTests).
                KvCommands.Clear();
            }
        }

        // ------------------------------------------------------------------ построение сцены

        /// <summary>
        /// ВЛАДЕЛЕЦ: хост + менеджер, занявший синглтон. `Awake` зовётся отражением, только если
        /// Unity его не вызвала сама при `AddComponent` (повторный `Awake` владельца удвоил бы
        /// подписки — приём из KvLeafWave4).
        /// </summary>
        private KazistovVvUIManager NewOwner(string suffix)
        {
            var host = new GameObject("KvUiDuplicate_" + suffix);
            hosts.Add(host);
            KazistovVvUIManager manager = null;
            Quietly(delegate
            {
                manager = host.AddComponent<KazistovVvUIManager>();
                if (KazistovVvUIManager.Instance != manager)
                    InvokeNonPublic(manager, "Awake", "менеджер интерфейса");
            });
            Assert.IsNotNull(manager, "менеджер не создался на хосте " + suffix);
            Assert.AreSame(manager, KazistovVvUIManager.Instance,
                "владелец не занял синглтон — рядом живёт чужой менеджер");
            return manager;
        }

        /// <summary>
        /// ДУБЛИКАТ: хост + менеджер, чей `Awake` гасит себя (синглтон уже занят владельцем).
        /// Ветка дубликата зовётся ВСЕГДА: если Unity `Awake` не вызвала — это единственный
        /// способ её выполнить; если вызвала — повторный проход безвреден (ветка ничего не
        /// подписывает и не регистрирует), а отложенный `Destroy` в EditMode всё равно не
        /// срабатывает — объект снимет сам тест через `DestroyImmediate`.
        /// </summary>
        private KazistovVvUIManager NewDuplicate(string suffix)
        {
            var host = new GameObject("KvUiDuplicate_" + suffix);
            hosts.Add(host);
            KazistovVvUIManager duplicate = null;
            Quietly(delegate
            {
                duplicate = host.AddComponent<KazistovVvUIManager>();
                InvokeNonPublic(duplicate, "Awake", "дубликат менеджера");
            });
            Assert.IsNotNull(duplicate, "дубликат не создался на хосте " + suffix);
            Assert.AreNotSame(KazistovVvUIManager.Instance, duplicate,
                "дубликат занял синглтон — сценарий теста не воспроизведён");
            return duplicate;
        }

        /// <summary>СКОЛЬКО ОБОЛОЧЕК (`KazistovVvCanvas`) построено под хостом менеджера.</summary>
        private static int CountShells(KazistovVvUIManager manager)
        {
            if (manager == null) return 0;
            int count = 0;
            foreach (Transform child in manager.transform)
                if (child.name == "KazistovVvCanvas") count++;
            return count;
        }

        // ------------------------------------------------------------------ вызовы и чистка

        /// <summary>ВЫЗЫВАТЬ ПРИВАТНЫЙ МЕТОД ОТРАЖЕНИЕМ (в EditMode штатные Unity-события не идут).</summary>
        private static void InvokeNonPublic(object target, string method, string label)
        {
            MethodInfo info = target.GetType().GetMethod(method,
                BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public);
            Assert.IsNotNull(info, "у " + label + " больше нет метода " + method +
                                    " — проверка потеряла смысл");
            try { info.Invoke(target, null); }
            catch (TargetInvocationException error)
            {
                Assert.Fail(method + " (" + label + ") упал: " + error.InnerException);
            }
        }

        /// <summary>
        /// ВЫПОЛНИТЬ ВЫЗОВ ПОД УЗКИМ ПОДАВЛЕНИЕМ ОШИБОК ЛОГА: `Destroy` в EditMode — ошибка
        /// «Destroy may not be called from edit mode», которую NUnit читает как провал, хотя
        /// ломания нет. Подавляем ТОЛЬКО вокруг вызова; сами проверки идут без подавления.
        /// </summary>
        private static void Quietly(Action action)
        {
            bool was = LogAssert.ignoreFailingMessages;
            LogAssert.ignoreFailingMessages = true;
            try { action(); }
            finally { LogAssert.ignoreFailingMessages = was; }
        }

        /// <summary>СБРОСИТЬ СТАТИЧЕСКОЕ СОБЫТИЕ — защита от подписки уничтоженного менеджера.</summary>
        private static void ClearStaticEvent(Type type, string name)
        {
            FieldInfo field = type.GetField(name,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            if (field == null) return;                       // события нет — проверять нечего
            if (!typeof(Delegate).IsAssignableFrom(field.FieldType)) return;
            field.SetValue(null, null);
        }

        /// <summary>ОБНУЛИТЬ СИНГЛТОН — живой менеджер чужой фикстуры сломал бы сценарий.</summary>
        private static void ResetInstance()
        {
            PropertyInfo property = typeof(KazistovVvUIManager).GetProperty("Instance",
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(property, "в менеджере больше нет Instance — фикстура не работает");
            property.SetValue(null, null);
        }
    }
}
