using Moon.Platform.Api.Modules.Funding;
using Xunit;

namespace Moon.Platform.Tests;

public sealed class IndividualReceiptContactTests
{
    [Fact]
    public void RegisteredGuestContactMustMatchExactTrustedReceipt()
    {
        var project=Guid.NewGuid();var contributor=Guid.NewGuid();
        var receipt=new VerifiedDirectReceipt(Guid.NewGuid(),project,Guid.NewGuid(),Guid.NewGuid(),
            Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),contributor,"INDIVIDUAL",1000,DateTimeOffset.UtcNow,
            new string('a',64),"fixture-payment","fixture-reconciliation","fixture-actor");
        // Synthetic test value only. No provider call.
        var contact=new RegisteredIndividualContact(project,contributor,"09000000000","fixture-checkout-source");
        Assert.True(IndividualReceiptContact.Matches(receipt,contact));
        Assert.False(IndividualReceiptContact.Matches(receipt with {ContributorKind="COMPANY"},contact));
        Assert.False(IndividualReceiptContact.Matches(receipt,contact with {ProjectId=Guid.NewGuid()}));
        Assert.False(IndividualReceiptContact.Matches(receipt,contact with {ContributorRef=Guid.NewGuid()}));
        Assert.False(IndividualReceiptContact.Matches(receipt,contact with {Mobile="0900000000"}));
        Assert.False(IndividualReceiptContact.Matches(receipt,contact with {SourceRef=""}));
        Assert.False(IndividualReceiptContact.Matches(receipt,contact with {SourceRef=new string('a',201)}));
    }
}
