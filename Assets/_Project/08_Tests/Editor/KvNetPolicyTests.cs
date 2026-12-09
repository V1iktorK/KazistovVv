#if UNITY_INCLUDE_TESTS
using System.Net;
using NUnit.Framework;
using KazistovVvFeatures;

namespace KazistovVvTests
{
    /// <summary>
    /// ПОЛИТИКА АДРЕСОВ СЕТЕВЫХ СЛУЖБ (#65 — вердикт ревьюера 08.12): пакеты принимаются
    /// только от известного адреса, чужие отклоняются. Токен (первая защита) уже проверяется
    /// существующими тестами пульта; здесь — второе условие: адрес.
    /// </summary>
    [Category(KvTestCategories.Fast)]
    public class KvNetPolicyTests
    {
        private static readonly IPAddress Tablet = IPAddress.Parse("10.0.0.5");
        private static readonly IPAddress Stranger = IPAddress.Parse("10.0.0.6");

        [Test]
        public void AddressAllowed_NullAddress_Rejected()
        {
            Assert.IsFalse(KvNetPolicy.AddressAllowed("", null), "без адреса пакет не принимается");
        }

        [Test]
        public void AddressAllowed_EmptyList_TokenOnlyMode()
        {
            Assert.IsTrue(KvNetPolicy.AddressAllowed("", Tablet),
                "пустой список = фильтр по адресу выключен (только токен)");
        }

        [Test]
        public void AddressAllowed_Loopback_AlwaysAllowed()
        {
            Assert.IsTrue(KvNetPolicy.AddressAllowed("10.0.0.5", IPAddress.Loopback),
                "loopback разрешён всегда — локальная отладка не должна ломаться фильтром");
        }

        [Test]
        public void AddressAllowed_List_MatchesOnlyListed()
        {
            Assert.IsTrue(KvNetPolicy.AddressAllowed("10.0.0.5;10.0.0.7", Tablet),
                "адрес из списка обязан приниматься");
            Assert.IsFalse(KvNetPolicy.AddressAllowed("10.0.0.5;10.0.0.7", Stranger),
                "адрес ВНЕ списка обязан отклоняться — это и есть смысл #65");
        }

        [Test]
        public void AcceptPeer_ConfiguredPeer_IsStrict()
        {
            IPEndPoint bound = null;
            Assert.IsTrue(KvNetPolicy.AcceptPeer(ref bound, new IPEndPoint(Tablet, 1), "10.0.0.5"),
                "настроенный собеседник принимается");
            Assert.IsFalse(KvNetPolicy.AcceptPeer(ref bound, new IPEndPoint(Stranger, 1), "10.0.0.5"),
                "чужой адрес при настроенном собеседнике отклоняется");
        }

        [Test]
        public void AcceptPeer_FirstSenderBinds_OthersRejected()
        {
            IPEndPoint bound = null;
            Assert.IsTrue(KvNetPolicy.AcceptPeer(ref bound, new IPEndPoint(Tablet, 1), ""),
                "первый отправитель становится собеседником");
            Assert.IsNotNull(bound, "привязка зафиксирована");
            Assert.IsTrue(KvNetPolicy.AcceptPeer(ref bound, new IPEndPoint(Tablet, 2), ""),
                "тот же адрес — принимается (порт не важен)");
            Assert.IsFalse(KvNetPolicy.AcceptPeer(ref bound, new IPEndPoint(Stranger, 1), ""),
                "чужие позы не принимаются — «подсунуть позу» нельзя (#65)");
        }
    }
}
#endif
