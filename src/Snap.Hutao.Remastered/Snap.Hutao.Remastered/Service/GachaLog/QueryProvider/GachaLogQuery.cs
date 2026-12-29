// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

namespace Snap.Hutao.Remastered.Service.GachaLog.QueryProvider;

public readonly struct GachaLogQuery
{
    public readonly string Message;
    public readonly string Query;
    public readonly bool IsOversea;

    public GachaLogQuery(string query)
        : this(query, DetectOverseaFromQuery(query))
    {
    }

    public GachaLogQuery(string query, bool isOversea)
    {
        Query = query;
        IsOversea = isOversea;
        Message = string.Empty;
    }

    private GachaLogQuery(string query, string message)
    {
        Query = query;
        Message = message;
    }

    public bool IsInvalid { get => string.IsNullOrEmpty(Message); }

    public static GachaLogQuery Invalid(string message)
    {
        return new(string.Empty, message);
    }

    private static bool DetectOverseaFromQuery(string query)
    {
        return query.Contains("region=os_", StringComparison.OrdinalIgnoreCase)
            || query.Contains("game_biz=hk4e_global", StringComparison.OrdinalIgnoreCase);
    }
}