using Aiursoft.Dotlang.AspNetTranslate.Models;
using Aiursoft.Dotlang.AspNetTranslate.Services;

namespace Aiursoft.Dotlang.Tests;

[TestClass]
public class DocumentAnalyserTests
{
    [TestMethod]
    public void AnalyseFile_EmptyAndWhitespace_ReturnsEmptyList()
    {
        Assert.AreEqual(0, DocumentAnalyser.AnalyseFile(string.Empty).Count);
        Assert.AreEqual(0, DocumentAnalyser.AnalyseFile("   \r\n\t  ").Count);
    }

    [TestMethod]
    public void AnalyseFile_ParsesTagsTextAndRazorParts()
    {
        const string html = "<div>Hello\\World</div>@Model.Title<span>End</span>";
        var parts = DocumentAnalyser.AnalyseFile(html);

        Assert.AreEqual(7, parts.Count);

        Assert.AreEqual(StringType.Tag, parts[0].StringType);
        Assert.AreEqual("<div>", parts[0].Content);
        Assert.AreEqual("<div>", parts[0].ToString());

        Assert.AreEqual(StringType.Text, parts[1].StringType);
        Assert.AreEqual("Hello/World", parts[1].Content);

        Assert.AreEqual(StringType.Tag, parts[2].StringType);
        Assert.AreEqual("</div>", parts[2].Content);

        Assert.AreEqual(StringType.Razor, parts[3].StringType);
        Assert.AreEqual("@Model.Title", parts[3].Content);

        Assert.AreEqual(StringType.Tag, parts[4].StringType);
        Assert.AreEqual("<span>", parts[4].Content);

        Assert.AreEqual(StringType.Text, parts[5].StringType);
        Assert.AreEqual("End", parts[5].Content);

        Assert.AreEqual(StringType.Tag, parts[6].StringType);
        Assert.AreEqual("</span>", parts[6].Content);
    }

    [TestMethod]
    public void AnalyseFile_TrailingTextAndRazorWithoutClosingTag()
    {
        var textOnly = DocumentAnalyser.AnalyseFile("Plain text without tags");
        Assert.AreEqual(1, textOnly.Count);
        Assert.AreEqual(StringType.Text, textOnly[0].StringType);
        Assert.AreEqual("Plain text without tags", textOnly[0].Content);

        var razorOnly = DocumentAnalyser.AnalyseFile("@DateTime.Now");
        Assert.AreEqual(1, razorOnly.Count);
        Assert.AreEqual(StringType.Razor, razorOnly[0].StringType);
        Assert.AreEqual("@DateTime.Now", razorOnly[0].Content);

        var closingBraceRazor = DocumentAnalyser.AnalyseFile("} trailing razor");
        Assert.AreEqual(1, closingBraceRazor.Count);
        Assert.AreEqual(StringType.Razor, closingBraceRazor[0].StringType);
        Assert.AreEqual("} trailing razor", closingBraceRazor[0].Content);

        var closingBraceBeforeTag = DocumentAnalyser.AnalyseFile("}<p>After</p>");
        Assert.AreEqual(4, closingBraceBeforeTag.Count);
        Assert.AreEqual(StringType.Razor, closingBraceBeforeTag[0].StringType);
        Assert.AreEqual("}", closingBraceBeforeTag[0].Content);
        Assert.AreEqual(StringType.Tag, closingBraceBeforeTag[1].StringType);
        Assert.AreEqual("<p>", closingBraceBeforeTag[1].Content);
    }

    [TestMethod]
    public void HtmlPart_PropertiesAndToString()
    {
        var part = new HtmlPart("initial")
        {
            StringType = StringType.Text,
            Content = "updated"
        };

        Assert.AreEqual(StringType.Text, part.StringType);
        Assert.AreEqual("updated", part.Content);
        Assert.AreEqual("updated", part.ToString());
    }
}
