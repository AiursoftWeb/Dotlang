using Aiursoft.Dotlang.AspNetTranslate.Services;

namespace Aiursoft.Dotlang.Tests
{
    [TestClass]
    public class CshtmlLocalizerTests
    {
        [TestMethod]
        public void TestExtractLocalizerKeys()
        {
            var localizer = new CshtmlLocalizer();
            var content = "<div>\n    <h1>@Localizer[\"Title\"]</h1>\n    <p>@Localizer[\"Content\"]</p>\n    <span>@Localizer[\"Escaped \\\"Quote\\\"\"]</span>\n</div>";

            var keys = localizer.ExtractLocalizerKeys(content);

            Assert.HasCount(3, keys);
            CollectionAssert.Contains(keys, "Title");
            CollectionAssert.Contains(keys, "Content");
            // CshtmlLocalizer unescapes \" to "
            CollectionAssert.Contains(keys, "Escaped \"Quote\"");
        }

        [TestMethod]
        public void TestExtractLocalizerKeysFromRazorCodeBlocksAndFormatArguments()
        {
            var localizer = new CshtmlLocalizer();
            var content = """
                @{
                    var slogans = new[]
                    {
                        Localizer["Today is the best day for you to switch to <span class='text-primary'>AnduinOS</span>"].Value,
                        Localizer["Everything you do on Ubuntu, you can do it on <span class='text-primary'>AnduinOS</span>"].Value,
                    };
                    var pending = Localizer["Pending: {0}", 3].Value;
                    var concatenated = Localizer["Part 1" + "Part 2"];
                }
                <h1>@Localizer["Explore {0} Free Recipes", Model.TotalRecipes.ToString("N0")]</h1>
                <span>@(Model.IsConfigured ? Localizer["Configured"] : Localizer["Not configured"])</span>
                <small>@v.SupportEndLabel@Localizer["Expired"]</small>
                <p>@Localizer[
                    "Escaped \"Quote\" for {0}",
                    userName
                ]</p>
                <span>@PermissionLocalizer["CanRead"]</span>
                <span>@(PermissionLocalizer["CanWrite"])</span>
                <span>@SettingsLocalizer["SettingName"]</span>
                <span>@viewLocalizer["OtherViewKey"]</span>
                """;

            var keys = localizer.ExtractLocalizerKeys(content);

            Assert.HasCount(8, keys);
            CollectionAssert.Contains(keys, "Today is the best day for you to switch to <span class='text-primary'>AnduinOS</span>");
            CollectionAssert.Contains(keys, "Everything you do on Ubuntu, you can do it on <span class='text-primary'>AnduinOS</span>");
            CollectionAssert.Contains(keys, "Pending: {0}");
            CollectionAssert.Contains(keys, "Explore {0} Free Recipes");
            CollectionAssert.Contains(keys, "Configured");
            CollectionAssert.Contains(keys, "Not configured");
            CollectionAssert.Contains(keys, "Expired");
            CollectionAssert.Contains(keys, "Escaped \"Quote\" for {0}");

            CollectionAssert.DoesNotContain(keys, "Part 1");
            CollectionAssert.DoesNotContain(keys, "CanRead");
            CollectionAssert.DoesNotContain(keys, "CanWrite");
            CollectionAssert.DoesNotContain(keys, "SettingName");
            CollectionAssert.DoesNotContain(keys, "OtherViewKey");
        }

        [TestMethod]
        public void TestProcess()
        {
            var localizer = new CshtmlLocalizer();
            var content = "<div>\n    <h1>Hello World</h1>\n    <p>This is a test.</p>\n</div>";

            var (transformed, keys) = localizer.Process(content);

            // Verify keys extracted
            Assert.HasCount(2, keys);
            CollectionAssert.Contains(keys, "Hello World");
            CollectionAssert.Contains(keys, "This is a test.");

            // Verify transformation
            StringAssert.Contains(transformed, "@Localizer[\"Hello World\"]");
            StringAssert.Contains(transformed, "@Localizer[\"This is a test.\"]");
        }

        [TestMethod]
        public void TestProcessWithExistingLocalizer()
        {
            var localizer = new CshtmlLocalizer();
            var content = "<div>\n    <p>@Localizer[\"Existing\"]</p>\n    <p>New Text</p>\n</div>";

            var (transformed, keys) = localizer.Process(content);

            Assert.HasCount(1, keys);
            CollectionAssert.Contains(keys, "New Text");

            StringAssert.Contains(transformed, "@Localizer[\"Existing\"]");
            StringAssert.Contains(transformed, "@Localizer[\"New Text\"]");
        }

        [TestMethod]
        public void TestProcessIgnoreRazor()
        {
             var localizer = new CshtmlLocalizer();
             var content = "@{ \n    var x = \"Don't translate me\"; \n}\n<div>\n    <p>Translate Me</p>\n</div>";
            
            var (_, keys) = localizer.Process(content);

            Assert.HasCount(1, keys);
            CollectionAssert.Contains(keys, "Translate Me");
            
            // Should not translate C# variable
            Assert.DoesNotContain("Don't translate me", keys);
        }
    }
}
