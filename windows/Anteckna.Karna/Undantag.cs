using System;
using System.Runtime.InteropServices;

namespace Anteckna
{
    /// <summary>Vilka fel appen kan logga och gå vidare från, där ett fel i en del (ljudet, talmotorn, en uppdatering,
    /// ett fönster) inte får stoppa resten. Fel som betyder att själva körningen är trasig (minnet slut, skrivet utanför
    /// minnet, ett program som inte går att läsa) släpps igenom, så att appen stannar i stället för att fortsätta i ett
    /// trasigt läge.</summary>
    internal static class Undantag
    {
        internal static bool GarAttHantera(Exception e) => e is not (OutOfMemoryException or AccessViolationException
            or InvalidProgramException or SEHException or StackOverflowException);
    }
}
