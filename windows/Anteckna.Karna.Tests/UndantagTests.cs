using System;
using System.IO;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace Anteckna.Prov
{
    [TestClass]
    internal sealed class UndantagTests
    {
        [TestMethod]
        public void FelIEnDelGarAttHantera()
        {
            Exception[] fel =
            [
                new IOException(), new UnauthorizedAccessException(), new HttpRequestException(), new JsonException(),
                new InvalidOperationException(), new OperationCanceledException(), new FormatException(),
            ];
            foreach (var e in fel) Assert.IsTrue(Undantag.GarAttHantera(e), e.GetType().Name);
        }

        [TestMethod]
        public void TrasigKorningSlappsIgenom()
        {
            if (Marshal.GetExceptionForHR(unchecked((int)0x8007000E)) is not OutOfMemoryException minnetSlut)
            {
                Assert.Fail("E_OUTOFMEMORY ska bli OutOfMemoryException");
                return;
            }
            Exception[] fel = [minnetSlut, new InsufficientMemoryException(), new InvalidProgramException()];
            foreach (var e in fel) Assert.IsFalse(Undantag.GarAttHantera(e), e.GetType().Name);
        }
    }
}
