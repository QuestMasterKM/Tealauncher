using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace Tealauncher.Core.Accounts;

public enum AccountType
{
    Offline,
    Microsoft,
    Tealauncher
}

public sealed class Account
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public AccountType Type { get; set; } = AccountType.Offline;
    public string Name { get; set; } = "";
    public string Uuid { get; set; } = "";
    public string? AccessToken { get; set; }
    public string? SocialToken { get; set; }
    public string? VerifiedName { get; set; }

    public string TypeLabel => Type switch
    {
        AccountType.Microsoft => "Microsoft",
        AccountType.Tealauncher => Loc.T("account.tealauncher"),
        _ => Loc.T("account.offline")
    };
}

public sealed class AccountData
{
    public string? SelectedId { get; set; }
    public List<Account> Accounts { get; set; } = [];
}

public static partial class AccountStore
{
    public static AccountData Load()
    {
        FileGuard.Check(AppPaths.AccountsFile);
        var data = JsonUtil.Load<AccountData>(AppPaths.AccountsFile) ?? new AccountData();
        var legacy = false;
        foreach (var a in data.Accounts)
        {
            legacy |= IsPlain(a.AccessToken) || IsPlain(a.SocialToken);
            a.AccessToken = Secrets.Unprotect(a.AccessToken);
            a.SocialToken = Secrets.Unprotect(a.SocialToken);
        }
        if (legacy) Save(data);
        return data;
    }

    static bool IsPlain(string? token) => !string.IsNullOrEmpty(token) && !token.StartsWith("dpapi:", StringComparison.Ordinal);

    public static void Save(AccountData data)
    {
        var stored = new AccountData
        {
            SelectedId = data.SelectedId,
            Accounts = data.Accounts.Select(a => new Account
            {
                Id = a.Id,
                Type = a.Type,
                Name = a.Name,
                Uuid = a.Uuid,
                AccessToken = Secrets.Protect(a.AccessToken),
                SocialToken = Secrets.Protect(a.SocialToken),
                VerifiedName = a.VerifiedName
            }).ToList()
        };
        JsonUtil.Save(AppPaths.AccountsFile, stored);
        FileGuard.Seal(AppPaths.AccountsFile);
    }

    public static bool IsValidOfflineName(string name) => NamePattern().IsMatch(name);

    public static Account CreateTealauncher(string name, string token) => new()
    {
        Type = AccountType.Tealauncher,
        Name = name,
        Uuid = OfflineUuid(name),
        SocialToken = token,
        VerifiedName = name
    };

    public static Account CreateOffline(string name) => new()
    {
        Type = AccountType.Offline,
        Name = name,
        Uuid = OfflineUuid(name)
    };

    public static string OfflineUuid(string name)
    {
        var hash = MD5.HashData(Encoding.UTF8.GetBytes("OfflinePlayer:" + name));
        hash[6] = (byte)((hash[6] & 0x0f) | 0x30);
        hash[8] = (byte)((hash[8] & 0x3f) | 0x80);
        return Convert.ToHexStringLower(hash);
    }

    [GeneratedRegex("^[A-Za-z0-9_]{3,16}$")]
    private static partial Regex NamePattern();
}
