using ArchoStorage.Domain;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace ArchoStorage.Tests
{
  [TestClass]
  public sealed class QuantityResolverTests
  {
    [TestMethod]
    public void EmptyOrZero_ResolvesToOneStackOrAvailable()
    {
      Assert.AreEqual(75L, QuantityResolver.ResolveRetrieveQuantity("", 75, 500));
      Assert.AreEqual(75L, QuantityResolver.ResolveRetrieveQuantity(null, 75, 500));
      Assert.AreEqual(75L, QuantityResolver.ResolveRetrieveQuantity("0", 75, 500));
      Assert.AreEqual(30L, QuantityResolver.ResolveRetrieveQuantity("0", 75, 30));
    }

    [TestMethod]
    public void ExplicitQuantity_ClampsToOneStackAndAvailable()
    {
      Assert.AreEqual(25L, QuantityResolver.ResolveRetrieveQuantity("25", 75, 500));
      Assert.AreEqual(75L, QuantityResolver.ResolveRetrieveQuantity("200", 75, 500));
      Assert.AreEqual(30L, QuantityResolver.ResolveRetrieveQuantity("50", 75, 30));
    }

    [TestMethod]
    public void NonStackable_AlwaysResolvesToOneWhenAvailable()
    {
      Assert.AreEqual(1L, QuantityResolver.ResolveRetrieveQuantity("", 1, 50));
      Assert.AreEqual(1L, QuantityResolver.ResolveRetrieveQuantity("0", 1, 50));
      Assert.AreEqual(1L, QuantityResolver.ResolveRetrieveQuantity("99", 1, 50));
      Assert.AreEqual(0L, QuantityResolver.ResolveRetrieveQuantity("1", 1, 0));
    }

    [TestMethod]
    public void SanitizeNumericInput_RemovesNonDigits()
    {
      Assert.AreEqual("123", QuantityResolver.SanitizeNumericInput("a1b2c3-"));
      Assert.AreEqual(string.Empty, QuantityResolver.SanitizeNumericInput("abc"));
    }

    [TestMethod]
    public void SanitizeNumericInput_HandlesPureDigitsAndLongInputsSafely()
    {
      const string pureDigits = "987654321";
      Assert.AreSame(pureDigits, QuantityResolver.SanitizeNumericInput(pureDigits));

      string longMixed = new string('x', 500) + "42" + new string('y', 500);
      Assert.AreEqual("42", QuantityResolver.SanitizeNumericInput(longMixed));
    }
  }
}
