using Capastrum.Acp.ClaudeCode;
using Capastrum.Acp.Protocol;
using Xunit;

namespace Capastrum.Acp.ClaudeCode.Tests;

public sealed class ClaudeCodePromptConverterTests
{
    [Fact]
    public void TextAndImageAreConverted()
    {
        var blocks = ClaudeCodePromptConverter.Convert(
            [
                new AcpTextContent { Text = "hello" },
                new AcpImageContent { Data = "abc", MimeType = "image/png" },
            ]);

        Assert.Equal(2, blocks.Count);

        Assert.Equal("text", blocks[0].Type);
        Assert.Equal("hello", blocks[0].Text);

        Assert.Equal("image", blocks[1].Type);
        Assert.Equal("image/png", blocks[1].Source?.MediaType);
        Assert.Equal("abc", blocks[1].Source?.Data);
    }

    [Fact]
    public void EmptyPromptProducesAnEmptyTextBlock()
    {
        var blocks = ClaudeCodePromptConverter.Convert([]);

        var block = Assert.Single(blocks);
        Assert.Equal("text", block.Type);
        Assert.Equal(string.Empty, block.Text);
    }

    [Fact]
    public void ResourceLinkBecomesText()
    {
        var blocks = ClaudeCodePromptConverter.Convert(
            [
                new AcpResourceLink { Name = "doc", Uri = "file:///doc.md" },
            ]);

        var block = Assert.Single(blocks);
        Assert.Equal("text", block.Type);
        Assert.Equal("[doc](file:///doc.md)", block.Text);
    }
}
