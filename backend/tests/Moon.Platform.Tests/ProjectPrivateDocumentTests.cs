using Moon.Platform.Api.Modules.Projects;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class ProjectPrivateDocumentTests
{
    [Fact]
    public void Document_change_rejects_non_pdf_and_ambiguous_removal()
    {
        Assert.False(ProjectPrivateDocument.Prepare(new("not base64")).Valid);
        Assert.False(ProjectPrivateDocument.Prepare(new(Convert.ToBase64String("<html>"u8))).Valid);
        Assert.False(ProjectPrivateDocument.Prepare(new(Convert.ToBase64String("%PDF-1.7"u8), Remove: true)).Valid);
        Assert.Equal((true, (byte[]?)null), ProjectPrivateDocument.Prepare(new(Remove: true)));
        Assert.False(ProjectPrivateDocument.Prepare(new(new string('A', ((ProjectPrivateDocument.MaxBytes + 2) / 3) * 4 + 1))).Valid);
    }

    [Fact]
    public void Document_receipt_requires_matching_bytes()
    {
        var bytes = "%PDF-1.7"u8.ToArray();
        var prepared = ProjectPrivateDocument.Prepare(new(Convert.ToBase64String(bytes)));
        Assert.True(prepared.Valid);
        Assert.True(ProjectPrivateDocument.Matches(ProjectCover.Digest(bytes), prepared.Data));
        Assert.False(ProjectPrivateDocument.Matches(ProjectCover.Digest(bytes), "%PDF-1.6"u8.ToArray()));
    }
}
