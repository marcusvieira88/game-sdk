using System;
using System.Collections.Generic;
using Marcusvieira88.GameAds.Internal;
using NUnit.Framework;

namespace Marcusvieira88.GameAds.Tests
{
    public class JsonTests
    {
        [Test]
        public void ParsesNestedStructures()
        {
            var obj = (Dictionary<string, object>)Json.Parse("{\"a\":1.5,\"b\":[true,false,null],\"c\":{\"d\":\"x\"},\"e\":-2e3}");
            Assert.AreEqual(1.5, obj.Num("a"));
            Assert.AreEqual(new List<object> { true, false, null }, obj.Arr("b"));
            Assert.AreEqual("x", obj.Obj("c").Str("d"));
            Assert.AreEqual(-2000, obj.Int("e"));
        }

        [Test]
        public void RoundTripsEscapes()
        {
            const string tricky = "quote\" backslash\\ newline\n tab\t unicode é ✓ \u0001";
            var json = Json.Serialize(new Dictionary<string, object> { ["s"] = tricky });
            Assert.AreEqual(tricky, ((Dictionary<string, object>)Json.Parse(json)).Str("s"));
            Assert.AreEqual("snowman ☃", ((Dictionary<string, object>)Json.Parse("{\"s\":\"snowman \\u2603\"}")).Str("s"));
        }

        [Test]
        public void SerializesPrimitivesInvariantly()
        {
            var json = Json.Serialize(new Dictionary<string, object>
            {
                ["i"] = 3, ["f"] = 0.25f, ["d"] = 1e21, ["b"] = true, ["n"] = null,
                ["e"] = AdPlacement.Rewarded, ["t"] = new DateTime(2026, 1, 2, 3, 4, 5, DateTimeKind.Utc),
                ["l"] = new List<string> { "a", "b" },
            });
            Assert.AreEqual("{\"i\":3,\"f\":0.25,\"d\":1E+21,\"b\":true,\"n\":null,\"e\":\"Rewarded\",\"t\":\"2026-01-02T03:04:05.000Z\",\"l\":[\"a\",\"b\"]}", json);
        }

        [TestCase("")]
        [TestCase("{")]
        [TestCase("{\"a\":}")]
        [TestCase("[1,2")]
        [TestCase("\"unterminated")]
        [TestCase("{\"a\":1} trailing")]
        [TestCase("nul")]
        public void RejectsMalformedInput(string input)
        {
            Assert.Throws<FormatException>(() => Json.Parse(input));
            Assert.IsFalse(Json.TryParseObject(input, out _));
        }

        [Test]
        public void AccessorsAreForgiving()
        {
            var obj = (Dictionary<string, object>)Json.Parse("{\"n\":\"not a number\",\"date\":\"2026-03-04T05:06:07.000Z\"}");
            Assert.AreEqual(7, obj.Int("n", 7));
            Assert.AreEqual(7, obj.Int("missing", 7));
            Assert.IsNull(obj.Obj("n"));
            Assert.AreEqual(new DateTime(2026, 3, 4, 5, 6, 7, DateTimeKind.Utc), obj.Date("date"));
        }
    }
}
