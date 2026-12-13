using System.ComponentModel.DataAnnotations;

namespace Moon.Platform.Api.Modules.Support;

public sealed class PublicFooterContactSettings
{
    public int Id { get; set; } = 1;
    [MaxLength(40)] public string? Phone { get; set; }
    [MaxLength(254)] public string? Email { get; set; }
    [MaxLength(500)] public string? Address { get; set; }
    [MaxLength(500)] public string? InstagramUrl { get; set; }
    [MaxLength(500)] public string? LinkedInUrl { get; set; }
    [MaxLength(500)] public string? TelegramUrl { get; set; }
    [MaxLength(500)] public string? BaleUrl { get; set; }
    public int Revision { get; set; } = 1;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
}

public sealed record UpdatePublicFooterContactSettings(
    int Revision,
    string? Phone,
    string? Email,
    string? Address,
    string? InstagramUrl,
    string? LinkedInUrl,
    string? TelegramUrl,
    string? BaleUrl);

public sealed record PublicFooterContactSettingsView(
    string? Phone,
    string? Email,
    string? Address,
    string? InstagramUrl,
    string? LinkedInUrl,
    string? TelegramUrl,
    string? BaleUrl,
    int Revision,
    DateTimeOffset UpdatedAtUtc)
{
    public static PublicFooterContactSettingsView From(PublicFooterContactSettings value) => new(
        value.Phone,value.Email,value.Address,value.InstagramUrl,value.LinkedInUrl,value.TelegramUrl,
        value.BaleUrl,value.Revision,value.UpdatedAtUtc);
}

public static class FooterContactSettingsValidation
{
    public static bool TryNormalize(UpdatePublicFooterContactSettings input,
        out UpdatePublicFooterContactSettings normalized)
    {
        normalized=input;
        if(input.Revision<=0||input.Revision==int.MaxValue)return false;
        if(!TryText(input.Phone,40,out var phone)||!ValidPhone(phone)
            ||!TryText(input.Email,254,out var email)
            ||!TryText(input.Address,500,out var address)
            ||!TryUrl(input.InstagramUrl,out var instagram)
            ||!TryUrl(input.LinkedInUrl,out var linkedIn)
            ||!TryUrl(input.TelegramUrl,out var telegram)
            ||!TryUrl(input.BaleUrl,out var bale))return false;
        if(email is not null&&!new EmailAddressAttribute().IsValid(email))return false;
        normalized=input with
        {
            Phone=phone,Email=email,Address=address,InstagramUrl=instagram,
            LinkedInUrl=linkedIn,TelegramUrl=telegram,BaleUrl=bale
        };
        return true;
    }

    private static bool TryText(string? value,int maximum,out string? normalized)
    {
        normalized=value?.Trim();
        if(string.IsNullOrEmpty(normalized)){normalized=null;return true;}
        return normalized.Length<=maximum&&!normalized.Any(char.IsControl);
    }

    private static bool ValidPhone(string? value) => value is null ||
        value.Count(char.IsDigit) is >=7 and <=20 &&
        value.All(c=>char.IsDigit(c)||"+-(). /".Contains(c));

    private static bool TryUrl(string? value,out string? normalized)
    {
        normalized=value?.Trim();
        if(string.IsNullOrEmpty(normalized)){normalized=null;return true;}
        return normalized.Length<=500&&Uri.TryCreate(normalized,UriKind.Absolute,out var uri)
            &&(uri.Scheme==Uri.UriSchemeHttp||uri.Scheme==Uri.UriSchemeHttps)&&!string.IsNullOrWhiteSpace(uri.Host)
            &&string.IsNullOrEmpty(uri.UserInfo);
    }
}
