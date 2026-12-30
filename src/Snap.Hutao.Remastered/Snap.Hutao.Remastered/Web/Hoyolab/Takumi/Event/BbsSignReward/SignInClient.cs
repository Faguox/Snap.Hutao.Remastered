// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.DependencyInjection.Annotation.HttpClient;
using Snap.Hutao.Remastered.Service;
using Snap.Hutao.Remastered.Service.Geetest;
using Snap.Hutao.Remastered.ViewModel.User;
using Snap.Hutao.Remastered.Web.Endpoint.Hoyolab;
using Snap.Hutao.Remastered.Web.Hoyolab.DataSigning;
using Snap.Hutao.Remastered.Web.Request.Builder;
using Snap.Hutao.Remastered.Web.Request.Builder.Abstraction;
using Snap.Hutao.Remastered.Web.Response;
using System.Net.Http;

namespace Snap.Hutao.Remastered.Web.Hoyolab.Takumi.Event.BbsSignReward;

[HttpClient(HttpClientConfiguration.XRpc)]
[PrimaryHttpMessageHandler(UseCookies = false)]
public sealed partial class SignInClient : ISignInClient
{
    private readonly IHttpRequestMessageBuilderFactory httpRequestMessageBuilderFactory;
    private readonly IGeetestService geetestService;
    private readonly CultureOptions cultureOptions;
    [FromKeyed(ApiEndpointsKind.Chinese)]
    private readonly IApiEndpoints apiEndpoints;
    private readonly HttpClient httpClient;

    [GeneratedConstructor]
    public partial SignInClient(IServiceProvider serviceProvider, HttpClient httpClient);

    private const string ChineseSignOrigin = "https://act.mihoyo.com";
    private const string ChineseSignReferer = "https://act.mihoyo.com/";

    public async ValueTask<Response<SignInRewardInfo>> GetInfoAsync(UserAndUid userAndUid, CancellationToken token = default)
    {
        HttpRequestMessageBuilder builder = httpRequestMessageBuilderFactory.Create()
            .SetRequestUri(apiEndpoints.LunaSolInfo(userAndUid.Uid, cultureOptions.LanguageCode))
            .SetUserCookieAndFpHeader(userAndUid, CookieType.Cookie)
            .SetHeader("Origin", ChineseSignOrigin)
            .SetReferer(ChineseSignReferer)
            .SetHeader("x-rpc-signgame", "hk4e")
            .Get();

        await builder.SignDataAsync(DataSignAlgorithmVersion.Gen1, SaltType.LK2, true).ConfigureAwait(false);

        Response<SignInRewardInfo>? resp = await builder
            .SendAsync<Response<SignInRewardInfo>>(httpClient, token)
            .ConfigureAwait(false);

        return Response.Response.DefaultIfNull(resp);
    }

    public async ValueTask<Response<SignInRewardReSignInfo>> GetResignInfoAsync(UserAndUid userAndUid, CancellationToken token = default)
    {
        HttpRequestMessageBuilder builder = httpRequestMessageBuilderFactory.Create()
            .SetRequestUri(apiEndpoints.LunaSolResignInfo(userAndUid.Uid, cultureOptions.LanguageCode))
            .SetUserCookieAndFpHeader(userAndUid, CookieType.Cookie)
            .SetHeader("Origin", ChineseSignOrigin)
            .SetReferer(ChineseSignReferer)
            .SetHeader("x-rpc-signgame", "hk4e")
            .Get();

        await builder.SignDataAsync(DataSignAlgorithmVersion.Gen1, SaltType.LK2, true).ConfigureAwait(false);

        Response<SignInRewardReSignInfo>? resp = await builder
            .SendAsync<Response<SignInRewardReSignInfo>>(httpClient, token)
            .ConfigureAwait(false);

        return Response.Response.DefaultIfNull(resp);
    }

    public async ValueTask<Response<Reward>> GetRewardAsync(Model.Entity.User user, CancellationToken token = default)
    {
        HttpRequestMessageBuilder builder = httpRequestMessageBuilderFactory.Create()
            .SetRequestUri(apiEndpoints.LunaSolHome(cultureOptions.LanguageCode))
            .SetUserCookieAndFpHeader(user, CookieType.Cookie)
            .SetHeader("Origin", ChineseSignOrigin)
            .SetReferer(ChineseSignReferer)
            .SetHeader("x-rpc-signgame", "hk4e")
            .Get();

        Response<Reward>? resp = await builder
            .SendAsync<Response<Reward>>(httpClient, token)
            .ConfigureAwait(false);

        return Response.Response.DefaultIfNull(resp);
    }

    public async ValueTask<Response<SignInResult>> ReSignAsync(UserAndUid userAndUid, CancellationToken token = default)
    {
        HttpRequestMessageBuilder builder = httpRequestMessageBuilderFactory.Create()
            .SetRequestUri(apiEndpoints.LunaSolReSign(cultureOptions.LanguageCode))
            .SetUserCookieAndFpHeader(userAndUid, CookieType.Cookie)
            .SetHeader("Origin", ChineseSignOrigin)
            .SetReferer(ChineseSignReferer)
            .SetHeader("x-rpc-signgame", "hk4e")
            .PostJson(new SignInData(apiEndpoints, userAndUid.Uid));

        await builder.SignDataAsync(DataSignAlgorithmVersion.Gen1, SaltType.LK2, true).ConfigureAwait(false);

        await builder.PrepareForRetryAsync(token).ConfigureAwait(false);

        Response<SignInResult>? resp = await builder
            .SendAsync<Response<SignInResult>>(httpClient, token)
            .ConfigureAwait(false);

        resp = await HandleRiskVerificationAsync(builder, resp, token).ConfigureAwait(false);
        return Response.Response.DefaultIfNull(resp);
    }

    public async ValueTask<Response<SignInResult>> SignAsync(UserAndUid userAndUid, CancellationToken token = default)
    {
        HttpRequestMessageBuilder builder = httpRequestMessageBuilderFactory.Create()
            .SetRequestUri(apiEndpoints.LunaSolSign())
            .SetUserCookieAndFpHeader(userAndUid, CookieType.Cookie)
            .SetHeader("Origin", ChineseSignOrigin)
            .SetReferer(ChineseSignReferer)
            .SetHeader("x-rpc-signgame", "hk4e")
            .PostJson(new SignInData(apiEndpoints, userAndUid.Uid));

        await builder.SignDataAsync(DataSignAlgorithmVersion.Gen1, SaltType.LK2, true).ConfigureAwait(false);

        await builder.PrepareForRetryAsync(token).ConfigureAwait(false);

        Response<SignInResult>? resp = await builder
            .SendAsync<Response<SignInResult>>(httpClient, token)
            .ConfigureAwait(false);

        resp = await HandleRiskVerificationAsync(builder, resp, token).ConfigureAwait(false);
        return Response.Response.DefaultIfNull(resp);
    }

    private async ValueTask<Response<SignInResult>?> HandleRiskVerificationAsync(HttpRequestMessageBuilder builder, Response<SignInResult>? resp, CancellationToken token)
    {
        if (resp is { ReturnCode: 0, Data: { IsRiskBlocked: true } firstRisk })
        {
            if (!string.IsNullOrWhiteSpace(firstRisk.Gt)
                && !string.IsNullOrWhiteSpace(firstRisk.Challenge)
                && await geetestService.TryVerifyGtChallengeAsync(firstRisk.Gt, firstRisk.Challenge, false, token).ConfigureAwait(false) is { } data)
            {
                builder
                    .RecreateRequest()
                    .SetHeader("Origin", ChineseSignOrigin)
                    .SetReferer(ChineseSignReferer)
                    .SetHeader("x-rpc-signgame", "hk4e")
                    .SetXrpcChallenge(data.Challenge, data.Validate);

                await builder.SignDataAsync(DataSignAlgorithmVersion.Gen1, SaltType.LK2, true).ConfigureAwait(false);

                resp = await builder
                    .SendAsync<Response<SignInResult>>(httpClient, token)
                    .ConfigureAwait(false);
            }
        }

        // MiHoYo returns retcode=0 even when risk control rejects sign-in (is_risk=true or success!=0).
        // Never allow a risk-blocked response to report ReturnCode == 0.
        if (resp is { ReturnCode: 0, Data: { IsRiskBlocked: true } finalRisk })
        {
            resp.ReturnCode = finalRisk.RiskCode != 0 ? finalRisk.RiskCode : -1;
            resp.Message = SH.ServiceSignInRiskVerificationFailed;
        }

        return resp;
    }
}