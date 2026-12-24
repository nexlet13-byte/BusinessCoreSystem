using BusinessCore.Application.Abstractions;
using BusinessCore.Application.Common;
using BusinessCore.Domain.Common;
using BusinessCore.Domain.Integration;
using BusinessCore.Domain.Permissions;
using Microsoft.EntityFrameworkCore;

namespace BusinessCore.Application.Integration;

/// <summary>連携用アカウントの一覧の1行。</summary>
/// <param name="Id">連携用アカウントの Id。</param>
/// <param name="Name">連携名。</param>
/// <param name="TokenPrefix">トークンの先頭部分（見分け用）。</param>
/// <param name="ExpiresOn">有効期限（null は期限なし）。</param>
/// <param name="RevokedAt">失効した日時（UTC。失効していなければ null）。</param>
/// <param name="LastUsedAt">最後に使われた日時（UTC）。</param>
/// <param name="IsUsable">今日、認証できるか。</param>
/// <param name="Permissions">許可している権限の要約（「入金：照会・登録」のような文字列）。</param>
public sealed record ApiClientListItem(
    int Id,
    string Name,
    string TokenPrefix,
    DateOnly? ExpiresOn,
    DateTime? RevokedAt,
    DateTime? LastUsedAt,
    bool IsUsable,
    IReadOnlyList<string> Permissions);

/// <summary>連携用アカウントの権限の1行（機能ごと）。</summary>
public sealed class ApiClientPermissionRow
{
    /// <summary>対象の機能。</summary>
    public PermissionFeature Feature { get; set; }

    /// <summary>照会を許可する。</summary>
    public bool View { get; set; }

    /// <summary>登録・変更を許可する。</summary>
    public bool Edit { get; set; }

    /// <summary>取消を許可する。</summary>
    public bool Cancel { get; set; }
}

/// <summary>連携用アカウントの入力（作成と、権限・有効期限の変更）。</summary>
public sealed class ApiClientInput
{
    /// <summary>連携用アカウントの Id（作成のときは 0）。</summary>
    public int Id { get; set; }

    /// <summary>連携名。作成のときだけ入力できる（変更すると、監査項目の記録と対応しなくなるため）。</summary>
    public string Name { get; set; } = string.Empty;

    /// <summary>有効期限（この日の終わりまで。空は期限なし）。</summary>
    public DateOnly? ExpiresOn { get; set; }

    /// <summary>機能ごとの権限。</summary>
    public List<ApiClientPermissionRow> Rows { get; set; } = [];

    /// <summary>設定できるすべての機能の行を、権限なしで並べた入力を作る。</summary>
    /// <returns>新規作成用の入力。</returns>
    public static ApiClientInput Blank() => new()
    {
        Rows = ApiClientService.Features.Select(f => new ApiClientPermissionRow { Feature = f }).ToList(),
    };
}

/// <summary>発行したトークン。トークンそのものは保存しないので、この1回しか取り出せない。</summary>
/// <param name="ApiClientId">連携用アカウントの Id。</param>
/// <param name="Name">連携名。</param>
/// <param name="Token">トークン。</param>
public sealed record IssuedApiToken(int ApiClientId, string Name, string Token);

/// <summary>連携用アカウントの管理（管理者の画面の処理）。作成、権限・有効期限の変更、トークンの再発行、失効。</summary>
/// <param name="db">データベース。</param>
/// <param name="timeProvider">今日の日付を決める時計。</param>
/// <param name="currentUser">操作している管理者（失効の更新者の記録に使う）。</param>
public sealed class ApiClientService(IAppDbContext db, TimeProvider timeProvider, ICurrentUser currentUser)
{
    /// <summary>連携用アカウントに付けられる機能。権限設定（権限を変える機能）は、トークンには付けない。</summary>
    public static IReadOnlyList<PermissionFeature> Features { get; } = PermissionFeatures.All.Where(f => f != PermissionFeature.Permissions).ToList();

    /// <summary>連携用アカウントの一覧を返す（連携名順）。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>一覧。</returns>
    public async Task<IReadOnlyList<ApiClientListItem>> ListAsync(CancellationToken ct = default)
    {
        var today = timeProvider.Today();
        var clients = await db.ApiClients.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        var permissions = (await db.ApiClientAccessRules.AsNoTracking().ToListAsync(ct))
            .GroupBy(p => p.ApiClientId).ToDictionary(g => g.Key, g => g.OrderBy(p => (int)p.Feature).ToList());
        return clients.Select(c => new ApiClientListItem(
            c.Id,
            c.Name,
            c.TokenPrefix,
            c.ExpiresOn,
            c.RevokedAt,
            c.LastUsedAt,
            c.IsUsableOn(today),
            Summarize(permissions.GetValueOrDefault(c.Id) ?? []))).ToList();
    }

    /// <summary>連携用アカウントの入力内容を返す。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>設定できるすべての機能の権限を含む入力内容。</returns>
    public async Task<ApiClientInput> GetAsync(int id, CancellationToken ct = default)
    {
        var client = await db.ApiClients.AsNoTracking().SingleOrDefaultAsync(c => c.Id == id, ct)
            ?? throw NotFoundException.For<ApiClient>(id);
        var rules = await db.ApiClientAccessRules.AsNoTracking().Where(p => p.ApiClientId == id).ToDictionaryAsync(p => p.Feature, ct);
        return new ApiClientInput
        {
            Id = id,
            Name = client.Name,
            ExpiresOn = client.ExpiresOn,
            Rows = Features.Select(f =>
            {
                var set = rules.TryGetValue(f, out var r) ? r.ToSet() : PermissionSet.None;
                return new ApiClientPermissionRow { Feature = f, View = set.View, Edit = set.Edit, Cancel = set.Cancel };
            }).ToList(),
        };
    }

    /// <summary>連携用アカウントを作り、トークンを発行する。</summary>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>発行したトークン（この1回しか見られない）。</returns>
    public async Task<IssuedApiToken> CreateAsync(ApiClientInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var name = NormalizeName(input.Name);
        ValidateExpiry(input.ExpiresOn);
        if (await db.ApiClients.AnyAsync(c => c.Name == name, ct))
        {
            throw new DomainException($"連携名「{name}」は、すでに使われています。");
        }

        // 権限の検査は、行を保存する前に済ませる（検査に落ちて、トークンのない使えるアカウントが残らないように）。
        var sets = BuildPermissions(input);
        var token = ApiToken.Generate();
        var client = new ApiClient { Name = name, ExpiresOn = input.ExpiresOn };
        SetToken(client, token);
        db.ApiClients.Add(client);
        await SaveAsync(ct);

        ApplyPermissions(client.Id, sets, existing: new Dictionary<PermissionFeature, ApiClientAccessRule>());
        await SaveAsync(ct);
        return new IssuedApiToken(client.Id, client.Name, token);
    }

    /// <summary>権限と有効期限を変更する（連携名は変えない）。失効したものは変更できない。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="input">入力内容。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task UpdateAsync(int id, ApiClientInput input, CancellationToken ct = default)
    {
        ArgumentNullException.ThrowIfNull(input);
        var client = await FindAsync(id, ct);
        if (client.RevokedAt is not null)
        {
            throw new DomainException("失効した連携用アカウントは変更できません。新しく作ってください。");
        }

        ValidateExpiry(input.ExpiresOn);
        var sets = BuildPermissions(input);
        client.ExpiresOn = input.ExpiresOn;
        var existing = await db.ApiClientAccessRules.Where(p => p.ApiClientId == id).ToDictionaryAsync(p => p.Feature, ct);
        ApplyPermissions(id, sets, existing);
        await SaveAsync(ct);
    }

    /// <summary>トークンを再発行する。以前のトークンは、その場で使えなくなる。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>発行したトークン（この1回しか見られない）。</returns>
    public async Task<IssuedApiToken> ReissueAsync(int id, CancellationToken ct = default)
    {
        var client = await FindAsync(id, ct);
        if (client.RevokedAt is not null)
        {
            throw new DomainException("失効した連携用アカウントのトークンは、再発行できません。新しく作ってください（失効した連携名は、そのままでは使えません）。");
        }

        if (!client.IsUsableOn(timeProvider.Today()))
        {
            throw new DomainException("有効期限が過ぎています。先に「権限・期限」で期限を延ばしてから、再発行してください。");
        }

        var token = ApiToken.Generate();
        SetToken(client, token);
        client.LastUsedAt = null;
        await SaveAsync(ct);
        return new IssuedApiToken(client.Id, client.Name, token);
    }

    /// <summary>連携用アカウントを失効させる（元に戻せない。トークンはその場で使えなくなる）。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    public async Task RevokeAsync(int id, CancellationToken ct = default)
    {
        // 読んでから保存する方式にすると、そのわずかな間にトークンが使われて「最後の使用」が書かれたとき（行バージョンが進む）、
        // 失効が競合で失敗してしまう。失効は必ず通したいので、条件付きの1回の更新にする（監査項目は自分で書く）。
        var now = timeProvider.GetUtcNow().UtcDateTime;
        var user = currentUser.UserName;
        var updated = await db.ApiClients.Where(c => c.Id == id && c.RevokedAt == null).ExecuteUpdateAsync(
            s => s.SetProperty(c => c.RevokedAt, now).SetProperty(c => c.UpdatedAt, now).SetProperty(c => c.UpdatedBy, user), ct);
        if (updated == 0 && !await db.ApiClients.AnyAsync(c => c.Id == id, ct))
        {
            throw NotFoundException.For<ApiClient>(id);
        }
    }

    /// <summary>連携名を整える。空は受け付けない。</summary>
    /// <param name="name">入力された連携名。</param>
    /// <returns>前後の空白を取った連携名。</returns>
    private static string NormalizeName(string? name)
    {
        var value = (name ?? string.Empty).Trim();
        if (value.Length == 0)
        {
            throw new DomainException("連携名を入力してください。");
        }

        if (value.Length > ApiClient.NameMaxLength)
        {
            throw new DomainException($"連携名は{ApiClient.NameMaxLength}文字以内で入力してください。");
        }

        return value;
    }

    /// <summary>トークンの情報（ハッシュと先頭部分）を設定する。</summary>
    /// <param name="client">連携用アカウント。</param>
    /// <param name="token">トークン。</param>
    private static void SetToken(ApiClient client, string token)
    {
        client.TokenHash = ApiToken.Hash(token);
        client.TokenPrefix = ApiToken.DisplayPrefix(token);
    }

    /// <summary>権限の要約を作る。</summary>
    /// <param name="rules">連携用アカウントの権限。</param>
    /// <returns>「入金：照会・登録」のような文字列。何もなければ空。</returns>
    private static List<string> Summarize(List<ApiClientAccessRule> rules)
        => rules.Select(r => (r.Feature, Set: r.ToSet()))
            .Where(x => x.Set.View || x.Set.Edit || x.Set.Cancel)
            .Select(x => $"{PermissionFeatures.Label(x.Feature)}：{string.Join("・", Levels(x.Set))}")
            .ToList();

    /// <summary>許可している操作の名前を返す。</summary>
    /// <param name="set">権限。</param>
    /// <returns>操作の表示名。</returns>
    private static IEnumerable<string> Levels(PermissionSet set)
    {
        if (set.View)
        {
            yield return PermissionFeatures.Label(PermissionLevel.View);
        }

        if (set.Edit)
        {
            yield return PermissionFeatures.Label(PermissionLevel.Edit);
        }

        if (set.Cancel)
        {
            yield return PermissionFeatures.Label(PermissionLevel.Cancel);
        }
    }

    /// <summary>有効期限が過去でないかを確かめる。</summary>
    /// <param name="expiresOn">有効期限。</param>
    private void ValidateExpiry(DateOnly? expiresOn)
    {
        if (expiresOn is { } date && date < timeProvider.Today())
        {
            throw new DomainException("有効期限は、今日以降の日付にしてください。");
        }
    }

    /// <summary>連携用アカウントを、更新できる状態で読む。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>連携用アカウント。</returns>
    private async Task<ApiClient> FindAsync(int id, CancellationToken ct)
        => await db.ApiClients.SingleOrDefaultAsync(c => c.Id == id, ct) ?? throw NotFoundException.For<ApiClient>(id);

    /// <summary>入力の権限を検査し、整えた権限を機能ごとに返す（何も保存しない）。</summary>
    /// <param name="input">入力内容。</param>
    /// <returns>機能ごとの権限（すべての機能がそろう）。</returns>
    private static Dictionary<PermissionFeature, PermissionSet> BuildPermissions(ApiClientInput input)
    {
        var posted = input.Rows.GroupBy(r => r.Feature).ToDictionary(g => g.Key, g => g.Last());
        if (!Features.All(posted.ContainsKey))
        {
            throw new DomainException("すべての機能の設定がそろっていません。画面を開き直して、もう一度保存してください。");
        }

        var sets = new Dictionary<PermissionFeature, PermissionSet>();
        foreach (var feature in Features)
        {
            var row = posted[feature];
            var set = new PermissionSet(row.View, row.Edit, row.Cancel);
            PermissionResolver.ValidateDepartment(feature, set);
            sets[feature] = set.Normalize(feature);
        }

        return sets;
    }

    /// <summary>整えた権限を、行に反映する。許可のない機能は、行を持たない。</summary>
    /// <param name="id">連携用アカウントの Id。</param>
    /// <param name="sets">機能ごとの権限（<see cref="BuildPermissions"/> の結果）。</param>
    /// <param name="existing">いまある行（機能ごと）。</param>
    private void ApplyPermissions(int id, Dictionary<PermissionFeature, PermissionSet> sets, Dictionary<PermissionFeature, ApiClientAccessRule> existing)
    {
        foreach (var (feature, set) in sets)
        {
            existing.TryGetValue(feature, out var rule);
            if (!set.View && !set.Edit && !set.Cancel)
            {
                if (rule is not null)
                {
                    db.ApiClientAccessRules.Remove(rule);
                }

                continue;
            }

            if (rule is null)
            {
                rule = new ApiClientAccessRule { ApiClientId = id, Feature = feature };
                db.ApiClientAccessRules.Add(rule);
            }

            (rule.CanView, rule.CanEdit, rule.CanCancel) = (set.View, set.Edit, set.Cancel);
        }
    }

    /// <summary>変更を保存し、同時更新や連携名の重複は、競合として扱う。</summary>
    /// <param name="ct">キャンセル通知。</param>
    /// <returns>非同期の処理。</returns>
    private async Task SaveAsync(CancellationToken ct)
    {
        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException ex) when (ex.InnerException?.Message.Contains("IX_ApiClients_Name", StringComparison.Ordinal) == true)
        {
            // 同じ連携名の作成が同時に起きた（先の確認をすり抜けた）場合。
            throw new DomainException("その連携名は、すでに使われています。", ex);
        }
        catch (DbUpdateException ex) when (ex is DbUpdateConcurrencyException || ex.InnerException?.Message.Contains("IX_", StringComparison.Ordinal) == true)
        {
            throw new ConcurrencyException("他のユーザーが先に更新しました。画面を開き直してから、もう一度操作してください。", ex);
        }
    }
}
