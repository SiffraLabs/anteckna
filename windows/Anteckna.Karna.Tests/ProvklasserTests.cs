using System;
using System.Linq;
using System.Reflection;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    /// <summary>Alla provklasser körs: var och en står här, har [TestClass] och minst ett prov. Listan skapar varje klass
    /// en gång, så att analysen ser att de används (MSTest skapar dem annars bara genom reflektion).</summary>
    [TestClass]
    internal sealed class ProvklasserTests
    {
        static readonly Type[] Alla =
        [
            Skapa<InstallningarTests>(), Skapa<LoggTests>(), Skapa<MotorklientTests>(), Skapa<OrdlistaTests>(),
            Skapa<ProvklasserTests>(), Skapa<SamtalTests>(), Skapa<TalaruppdelningTests>(), Skapa<TaldelareTests>(),
            Skapa<UndantagTests>(), Skapa<UppdateringTests>(),
        ];

        static Type Skapa<T>() where T : new()
        {
            _ = new T();
            return typeof(T);
        }

        [TestMethod]
        public void VarjeProvklassHarTestClassOchProv()
        {
            foreach (var t in Alla)
            {
                Assert.IsNotNull(t.GetCustomAttribute<TestClassAttribute>(), t.Name);
                Assert.IsTrue(t.GetMethods().Any(m => m.GetCustomAttribute<TestMethodAttribute>() != null), t.Name);
            }
        }

        [TestMethod]
        public void ListanHarAllaProvklasser()
        {
            var iAssemblyn = typeof(ProvklasserTests).Assembly.GetTypes().Where(t => t.Name.EndsWith("Tests", StringComparison.Ordinal)).Select(t => t.Name).Order();
            Assert.AreEqual(string.Join(", ", iAssemblyn), string.Join(", ", Alla.Select(t => t.Name).Order()));
        }
    }
}
