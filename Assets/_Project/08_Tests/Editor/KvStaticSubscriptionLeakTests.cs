// ================================================================================================
//  KvStaticSubscriptionLeakTests.cs — EditMode-ТЕСТЫ пула «статические подписки».
//
//  ОТКУДА ЗАДАЧА. Ревью нашло два блокера утечки подписок — компонент подписывается на
//  статическое событие при СБОРКЕ, но не снимает подписку при УНИЧТОЖЕНИИ:
//    1) `KvTutorial.Build()` → `KvCommands.Executed += OnCommandExecuted`
//       (Features/KvTutorial.cs, строка подписки — в `Build`);
//    2) `KvGamepadHud.Build()` → `KvGamepadLayouts.Changed += ApplyLayout`
//       (UI/Zones/KvGamepadHud.cs, там же `Instance` не сбрасывался).
//  Статическое событие живёт дольше сцены: уничтоженный компонент остаётся в списке
//  рассылки, получает вызовы по мёртвому объекту и держит память между сессиями.
//
//  ЧТО ПРОВЕРЯЕТСЯ — ЧЁРНЫЙ ЯЩИК (без чтения исходников, храповик P4-3). Через отражение
//  читается число обработчиков статического события (поле-подложка field-like события),
//  компонент собирается (`Build`/`Create`) и уничтожается несколько раз подряд, и после
//  КАЖДОГО уничтожения счётчик обязан вернуться к исходному значению. Рост на единицу с
//  каждой пересборкой = утечка = провал теста. Абсолютный ноль не требуется — чужие
//  подписчики других тестов входят в базовую линию.
//
//  ПРЕДУСЛОВИЕ тоже проверяется: сборка подписывает ровно одного обработчика (защита
//  «минус перед плюсом» не даёт двойной подписки при пересборке).
//
//  ЧИСТКА. Объекты снимаются `DestroyImmediate` (паттерн проекта `DestroyOwned`:
//  `isPlaying ? Destroy : DestroyImmediate`; здесь всегда EditMode), канвас туториала —
//  дочерний объект, поэтому уходит вместе с хостом: после теста сцена пуста,
//  статические события без подписчиков этого теста, `KvGamepadHud.Instance == null`.
//
//  КАТЕГОРИЯ. Клон не содержит `KvTestCategories` (константы проекта Fast/Slow появились
//  позже), поэтому категория задана строками: «AQA» — по конвенции этого дерева тестов,
//  «Fast» — то же значение, что и `KvTestCategories.Fast` в основном проекте.
// ================================================================================================

using System.Reflection;
using KazistovVvFeatures;
using KazistovVvUI;
using NUnit.Framework;
using UnityEngine;

namespace KazistovVvTests
{
    /// <summary>Пул «статические подписки»: после уничтожения компонента число подписчиков статического события не растёт при повторных сборках.</summary>
    [Category("AQA")]
    [Category("Fast")]
    public class KvStaticSubscriptionLeakTests
    {
        /// <summary>Число обработчиков статического события (поле-подложка field-like события).</summary>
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

        private static int SubscriberCount(System.Type type, string eventName)
        {
            FieldInfo field = type.GetField(eventName,
                BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assert.IsNotNull(field, type.Name + "." + eventName + " — поле события не найдено");
            System.Delegate handlers = (System.Delegate)field.GetValue(null);
            return handlers == null ? 0 : handlers.GetInvocationList().Length;
        }

        // ================================================================ 1. KvTutorial

        /// <summary>
        /// ТУТОРИАЛ: после уничтожения подписчик `KvCommands.Executed` СНИМАЕТСЯ.
        ///
        /// ЧТО БЫЛО. `Build()` подписывался на статическое событие («минус перед плюсом» —
        /// защита от двойной подписки), но парной отписки не существовало: каждый цикл
        /// «собрать → уничтожить» прибавлял обработчик навсегда.
        ///
        /// ЧТО СТАЛО. `OnDisable`/`OnDestroy` снимают подписку — после уничтожения счётчик
        /// возвращается к базовой линии, и повторные сборки его не растят.
        /// </summary>
        [Test]
        public void KvTutorial_RepeatedBuildAndDestroy_DoesNotGrowExecutedSubscribers()
        {
            int baseline = SubscriberCount(typeof(KvCommands), "Executed");

            for (int pass = 1; pass <= 3; pass++)
            {
                GameObject host = new GameObject("KvSubL_Tutorial");
                try
                {
                    KvTutorial tutorial = host.AddComponent<KvTutorial>();
                    tutorial.Build(null);
                    Assert.AreEqual(baseline + 1, SubscriberCount(typeof(KvCommands), "Executed"),
                        "предусловие: Build обязан подписывать ровно одного обработчика " +
                        "(«минус перед плюсом» исключает двойную подписку)");
                }
                finally
                {
                    // EditMode НЕ вызывает OnDestroy/OnDisable при DestroyImmediate (проба) —
                    // зовём коллбэки напрямую; в PlayMode их зовёт Unity по этим же именам.
                    KvTutorial t = host.GetComponent<KvTutorial>();
                    if (t != null) { InvokeUnityCallback(t, "OnDisable"); InvokeUnityCallback(t, "OnDestroy"); }
                    UnityEngine.Object.DestroyImmediate(host);
                }

                Assert.AreEqual(baseline, SubscriberCount(typeof(KvCommands), "Executed"),
                    "пересборка " + pass + ": после уничтожения KvTutorial подписчик " +
                    "KvCommands.Executed обязан сниматься — статическое событие держало бы " +
                    "мёртвый компонент (утечка подписок)");
            }
        }

        // ================================================================ 2. KvGamepadHud

        /// <summary>
        /// ИНДИКАТОР ГЕЙМПАДА: после уничтожения подписчик `KvGamepadLayouts.Changed`
        /// СНИМАЕТСЯ, а `Instance` СБРАСЫВАЕТСЯ в null.
        ///
        /// ЧТО БЫЛО. `Build()` подписывался на смену раскладки без парной отписки, и
        /// `Instance` продолжал указывать на уничтоженный компонент (по образцу
        /// `KvModeBadge.OnDestroy`: отписка + `if (Instance == this) Instance = null`).
        ///
        /// ЧТО СТАЛО. `OnDestroy` делает и то, и другое — цикл «собрать → уничтожить»
        /// не растит число подписчиков и не оставляет висячий `Instance`.
        /// </summary>
        [Test]
        public void KvGamepadHud_RepeatedCreateAndDestroy_DoesNotGrowLayoutSubscribers()
        {
            int baseline = SubscriberCount(typeof(KvGamepadLayouts), "Changed");

            for (int pass = 1; pass <= 3; pass++)
            {
                GameObject canvasHost = new GameObject("KvSubL_HudCanvas", typeof(RectTransform));
                try
                {
                    KvGamepadHud hud = KvGamepadHud.Create((RectTransform)canvasHost.transform);
                    Assert.AreSame(hud, KvGamepadHud.Instance,
                        "предусловие: Create выставляет Instance на собранный индикатор");
                    Assert.AreEqual(baseline + 1, SubscriberCount(typeof(KvGamepadLayouts), "Changed"),
                        "предусловие: сборка индикатора подписывается на смену раскладки " +
                        "ровно одного обработчика");
                }
                finally
                {
                    // EditMode НЕ вызывает OnDestroy при DestroyImmediate (проба) — зовём
                    // коллбэк напрямую; в PlayMode его зовёт Unity по этому же имени.
                    KvGamepadHud h = canvasHost.GetComponentInChildren<KvGamepadHud>();
                    if (h != null) InvokeUnityCallback(h, "OnDestroy");
                    UnityEngine.Object.DestroyImmediate(canvasHost);
                }

                Assert.AreEqual(baseline, SubscriberCount(typeof(KvGamepadLayouts), "Changed"),
                    "пересборка " + pass + ": после уничтожения KvGamepadHud подписчик " +
                    "KvGamepadLayouts.Changed обязан сниматься (утечка подписок)");
                Assert.IsNull(KvGamepadHud.Instance,
                    "пересборка " + pass + ": после уничтожения Instance обязан сбрасываться " +
                    "(по образцу KvModeBadge.OnDestroy), иначе ссылка ведёт на мёртвый объект");
            }
        }
    }
}
