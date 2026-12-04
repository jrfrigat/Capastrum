using Capastrum.Acp.Protocol;

namespace Capastrum.Acp.ClaudeCode;

internal static class ClaudeCodePromptConverter
{
    public static IReadOnlyList<ClaudeCodeWireContentBlock> Convert(
        IReadOnlyList<AcpContentBlock> prompt)
    {
        ArgumentNullException.ThrowIfNull(prompt);

        var blocks = new List<ClaudeCodeWireContentBlock>(prompt.Count);

        foreach (var block in prompt)
        {
            switch (block)
            {
                case AcpTextContent text:
                    blocks.Add(new ClaudeCodeWireContentBlock
                    {
                        Type = "text",
                        Text = text.Text,
                    });
                    break;

                case AcpImageContent image:
                    blocks.Add(new ClaudeCodeWireContentBlock
                    {
                        Type = "image",
                        Source = new ClaudeCodeWireImageSource
                        {
                            MediaType = image.MimeType,
                            Data = image.Data,
                        },
                    });
                    break;

                case AcpResourceLink link:
                    blocks.Add(new ClaudeCodeWireContentBlock
                    {
                        Type = "text",
                        Text = $"[{link.Name}]({link.Uri})",
                    });
                    break;

                case AcpEmbeddedResource { Resource.Text: { } resourceText }:
                    blocks.Add(new ClaudeCodeWireContentBlock
                    {
                        Type = "text",
                        Text = resourceText,
                    });
                    break;

                case AcpAudioContent:
                    blocks.Add(new ClaudeCodeWireContentBlock
                    {
                        Type = "text",
                        Text = "Audio content is not supported by this agent.",
                    });
                    break;
            }
        }

        if (blocks.Count == 0)
        {
            blocks.Add(new ClaudeCodeWireContentBlock
            {
                Type = "text",
                Text = string.Empty,
            });
        }

        return blocks;
    }
}
