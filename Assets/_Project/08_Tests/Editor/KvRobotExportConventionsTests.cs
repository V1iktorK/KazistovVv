#if UNITY_INCLUDE_TESTS
using NUnit.Framework;
using UnityEngine;
using KazistovVvFeatures;

namespace KazistovVvTests
{
    /// <summary>
    /// СОГЛАШЕНИЯ ЭКСПОРТА РОБОТА (#75, #76 — вердикт ревьюера 08.12).
    ///
    /// #75. ПРИЗМАТИЧЕСКИЕ ОСИ — МИЛЛИМЕТРЫ. KRL/KAREL/RAPID заявляют миллиметры, а внутренняя
    /// призматическая ось (SCARA Z) живёт в метрах: без ×1000 реальный робот едет в 1000 раз
    /// меньше нужного.
    ///
    /// #76. СИСТЕМА КООРДИНАТ КОНТРОЛЛЕРА. Импорт собирает робота с поворотом корня −90° X
    /// (URDF/контроллеры — Z-вверх, Unity — Y-вверх); экспорт обязан идти обратным поворотом
    /// +90° X: (x, y, z) → (x, −z, y), иначе оси траектории не совпадают с базой робота.
    ///
    /// Проверяется через ПУБЛИЧНЫЙ API (ProgramText) — как и требовал аудит S43.
    /// </summary>
    [Category(KvTestCategories.Fast)]
    public class KvRobotExportConventionsTests
    {
        private const string Robot = "robot-test";

        private static string Program(KvRobotLanguage language, double[][] q, Vector3[] tcp,
            Quaternion[] flange, bool[] prism)
        {
            return new KvRobotExporter { maxPoints = 160 }
                .ProgramText(q, tcp, flange, Robot, language, 0, "метки-нет", 1.0, 1.0, prism);
        }

        // ---------------------------------------------------------- #75 призматика

        [Test]
        public void PrismaticAxes_AreMillimeters_InAllLanguages()
        {
            double[][] q = { new[] { 0.5, 0.25 } };
            Vector3[] tcp = { Vector3.zero };
            Quaternion[] fl = { Quaternion.identity };
            bool[] prism = { false, true };   // вторая ось — призматическая (0.25 м = 250 мм)

            string krl = Program(KvRobotLanguage.Krl, q, tcp, fl, prism);
            StringAssert.Contains("A1 0.500", krl, "ротационная ось должна остаться в градусах");
            StringAssert.Contains("A2 250.000", krl, "призматическая ось KRL обязана быть в миллиметрах");

            string karel = Program(KvRobotLanguage.Karel, q, tcp, fl, prism);
            StringAssert.Contains("0.500, 250.000", karel, "призматическая ось KAREL обязана быть в миллиметрах");

            string rapid = Program(KvRobotLanguage.Rapid, q, tcp, fl, prism);
            StringAssert.Contains("0.500,250.000", rapid, "призматическая ось RAPID обязана быть в миллиметрах");
        }

        [Test]
        public void RotationalAxes_StayUnchanged_WithoutPrismaticFlags()
        {
            double[][] q = { new[] { 0.5, 0.25 } };
            Vector3[] tcp = { Vector3.zero };
            Quaternion[] fl = { Quaternion.identity };

            string krl = Program(KvRobotLanguage.Krl, q, tcp, fl, null);
            StringAssert.Contains("A2 0.250", krl,
                "без признаков призматики значение не должно умножаться (обратная совместимость API)");
        }

        // ---------------------------------------------------------- #76 координаты

        [Test]
        public void Cartesian_ConvertsUnityYupToControllerZup()
        {
            // Unity (0, 1, 0) = «вверх» → контроллер (0, 0, 1) = 1000 мм по Z.
            double[][] q = { new[] { 0.0 } };
            Vector3[] tcp = { new Vector3(0f, 1f, 0f) };
            Quaternion[] fl = { Quaternion.identity };

            string krl = Program(KvRobotLanguage.Krl, q, tcp, fl, null);
            StringAssert.Contains("X 0.000, Y 0.000, Z 1000.000", krl,
                "позиция должна быть приведена к системе контроллера (Z-вверх, мм)");
            StringAssert.Contains("A 90.000, B 0.000, C 0.000", krl,
                "ориентация identity в Unity — это +90° вокруг X в системе контроллера");
        }

        [Test]
        public void CartesianRapid_UsesControllerQuaternion()
        {
            double[][] q = { new[] { 0.0 } };
            Vector3[] tcp = { new Vector3(0f, 1f, 0f) };
            Quaternion[] fl = { Quaternion.identity };

            string rapid = Program(KvRobotLanguage.Rapid, q, tcp, fl, null);
            StringAssert.Contains("0.000,0.000,1000.000],[0.70711,0.70711,0.00000,0.00000", rapid,
                "robtarget: позиция в мм по Z и кватернион, приведённый к контроллерной системе");
        }

        [Test]
        public void CartesianKarel_WprOrder_MatchesControllerConvention()
        {
            double[][] q = { new[] { 0.0 } };
            Vector3[] tcp = { new Vector3(0f, 1f, 0f) };
            Quaternion[] fl = { Quaternion.identity };

            string karel = Program(KvRobotLanguage.Karel, q, tcp, fl, null);
            StringAssert.Contains("0.000, 0.000, 1000.000, 0.000, 0.000, 90.000", karel,
                "POSITION(x,y,z,w,p,r): W вокруг Z, P вокруг Y, R вокруг X");
        }
    }
}
#endif
