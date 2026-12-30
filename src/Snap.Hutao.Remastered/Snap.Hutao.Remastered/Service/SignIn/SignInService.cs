// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.DependencyInjection.Abstraction;
using Snap.Hutao.Remastered.Core.LifeCycle;
using Snap.Hutao.Remastered.Service.Notification;
using Snap.Hutao.Remastered.UI.Xaml.Behavior.Action;
using Snap.Hutao.Remastered.UI.Xaml.View.Window.WebView2;
using Snap.Hutao.Remastered.ViewModel.User;
using Snap.Hutao.Remastered.Web.Hoyolab.Takumi.Event.BbsSignReward;
using Snap.Hutao.Remastered.Web.Response;

namespace Snap.Hutao.Remastered.Service.SignIn;

[Service(ServiceLifetime.Singleton, typeof(ISignInService))]
public sealed partial class SignInService : ISignInService
{
    private readonly ICurrentXamlWindowReference currentXamlWindowReference;
    private readonly IServiceProvider serviceProvider;
    private readonly ISignInStateCache signInStateCache;
    private readonly ITaskContext taskContext;
    private readonly IMessenger messenger;
    private readonly ILogger<SignInService> logger;

    [GeneratedConstructor]
    public partial SignInService(IServiceProvider serviceProvider);

    public bool TryGetCachedStatus(string uid, [NotNullWhen(true)] out SignInStatus? status)
    {
        return signInStateCache.TryGet(uid, out status);
    }

    public async ValueTask<SignInStatus> GetSignInStatusAsync(UserAndUid userAndUid, CancellationToken token = default)
    {
        using (await signInStateCache.AcquireUidLockAsync(userAndUid.Uid.Value, token).ConfigureAwait(false))
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            ISignInClient signInClient = scope.ServiceProvider
                .GetRequiredService<IOverseaSupportFactory<ISignInClient>>()
                .Create(userAndUid.IsOversea);

            Response<SignInRewardInfo> infoResponse = await signInClient.GetInfoAsync(userAndUid, token).ConfigureAwait(false);
            if (!ResponseValidator.TryValidateWithoutUINotification(infoResponse, out SignInRewardInfo? info))
            {
                string errorMessage = string.IsNullOrWhiteSpace(infoResponse.Message)
                    ? SH.ServiceSignInInfoRequestFailed
                    : infoResponse.Message;
                logger.LogWarning("GetInfoAsync failed for uid {Uid}: retcode={RetCode}, message={Message}", userAndUid.Uid.Value, infoResponse.ReturnCode, errorMessage);
                return new(false, false, false, false, 0, 0, null, null, 0, errorMessage);
            }

            Award? award = await TryGetAwardForDayAsync(signInClient, userAndUid.User, info.IsSign ? info.TotalSignDay - 1 : info.TotalSignDay, token).ConfigureAwait(false);
            string summary = info.FirstBind
                ? "首次绑定米游社，请先通过网页签到页面完成首次签到"
                : info.IsSign
                    ? FormatAlreadySignedMessage(info.TotalSignDay, award)
                    : FormatPendingSignMessage(info.TotalSignDay, award);

            SignInStatus status = new(
                IsRequestSucceeded: true,
                IsSignedIn: info.IsSign,
                WasAlreadySignedIn: info.IsSign,
                FirstBind: info.FirstBind,
                TotalSignDay: info.TotalSignDay,
                SignCountMissed: info.SignCountMissed,
                Today: info.Today,
                AwardName: award?.Name,
                AwardCount: award?.Count ?? 0,
                Message: summary);

            signInStateCache.Set(userAndUid.Uid.Value, status);
            messenger.Send(new SignInStatusChangedMessage(userAndUid, status));
            return status;
        }
    }

    public async ValueTask<bool> ClaimSignInRewardAsync(UserAndUid userAndUid, bool fallbackToWebView2 = true, CancellationToken token = default)
    {
        SignInStatus status = await ClaimSignInRewardDetailedAsync(userAndUid, fallbackToWebView2, showNotification: true, showAlreadySignedNotification: true, token).ConfigureAwait(false);
        return status.IsSignedIn;
    }

    public async ValueTask<SignInStatus> ClaimSignInRewardDetailedAsync(UserAndUid userAndUid, bool fallbackToWebView2 = true, bool showNotification = true, bool showAlreadySignedNotification = true, CancellationToken token = default)
    {
        using (await signInStateCache.AcquireUidLockAsync(userAndUid.Uid.Value, token).ConfigureAwait(false))
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            ISignInClient signInClient = scope.ServiceProvider
                .GetRequiredService<IOverseaSupportFactory<ISignInClient>>()
                .Create(userAndUid.IsOversea);

            // Step 1: Check actual server-side sign-in state before calling SignAsync.
            Response<SignInRewardInfo> preInfoResponse = await signInClient.GetInfoAsync(userAndUid, token).ConfigureAwait(false);
            if (ResponseValidator.TryValidateWithoutUINotification(preInfoResponse, out SignInRewardInfo? preInfo))
            {
                if (preInfo.FirstBind)
                {
                    const string firstBindMsg = "该账号为首次绑定米游社，请先在网页签到页面手动完成首次签到。";
                    logger.LogWarning("Sign-in skipped for uid {Uid}: first_bind=true", userAndUid.Uid.Value);
                    if (showNotification)
                    {
                        messenger.Send(InfoBarMessage.Warning(firstBindMsg));
                    }

                    if (fallbackToWebView2)
                    {
                        await FallbackToWebView2SignInAsync().ConfigureAwait(false);
                    }

                    SignInStatus firstBindStatus = new(true, false, false, true, preInfo.TotalSignDay, preInfo.SignCountMissed, preInfo.Today, null, 0, firstBindMsg);
                    signInStateCache.Set(userAndUid.Uid.Value, firstBindStatus);
                    messenger.Send(new SignInStatusChangedMessage(userAndUid, firstBindStatus));
                    return firstBindStatus;
                }

                if (preInfo.IsSign)
                {
                    Award? award = await TryGetAwardForDayAsync(signInClient, userAndUid.User, preInfo.TotalSignDay - 1, token).ConfigureAwait(false);
                    string alreadyMsg = FormatAlreadySignedMessage(preInfo.TotalSignDay, award);
                    logger.LogInformation("UID {Uid} already signed in on server (total_sign_day={TotalSignDay})", userAndUid.Uid.Value, preInfo.TotalSignDay);

                    if (showNotification && showAlreadySignedNotification)
                    {
                        messenger.Send(InfoBarMessage.Success(alreadyMsg));
                    }

                    SignInStatus alreadyStatus = new(true, true, true, false, preInfo.TotalSignDay, preInfo.SignCountMissed, preInfo.Today, award?.Name, award?.Count ?? 0, alreadyMsg);
                    signInStateCache.Set(userAndUid.Uid.Value, alreadyStatus);
                    messenger.Send(new SignInStatusChangedMessage(userAndUid, alreadyStatus));
                    return alreadyStatus;
                }
            }

            // Step 2: Execute sign-in request.
            Response<SignInResult> resultResponse = await signInClient.SignAsync(userAndUid, token).ConfigureAwait(false);
            logger.LogInformation(
                "SignAsync response for uid {Uid}: retcode={RetCode}, message={Message}, isRisk={IsRisk}, riskCode={RiskCode}, success={Success}",
                userAndUid.Uid.Value,
                resultResponse.ReturnCode,
                resultResponse.Message,
                resultResponse.Data?.IsRisk,
                resultResponse.Data?.RiskCode,
                resultResponse.Data?.Success);

            bool serverReportedAlreadySigned = resultResponse.ReturnCode is (int)KnownReturnCode.AlreadySignedIn;
            bool apiCallSucceeded = !serverReportedAlreadySigned
                && ResponseValidator.TryValidateWithoutUINotification(resultResponse, out SignInResult? result)
                && !result.IsRiskBlocked;

            if (!apiCallSucceeded && !serverReportedAlreadySigned)
            {
                string message = resultResponse.Message;
                if (string.IsNullOrEmpty(message))
                {
                    message = $"RiskCode: {resultResponse.Data?.RiskCode}";
                }

                if (showNotification)
                {
                    messenger.Send(InfoBarMessage.Error(SH.FormatServiceSignInClaimRewardFailed(message)));
                }

                if (fallbackToWebView2)
                {
                    await FallbackToWebView2SignInAsync().ConfigureAwait(false);
                }

                return new(false, false, false, false, 0, 0, null, null, 0, SH.FormatServiceSignInClaimRewardFailed(message));
            }

            // Step 3: Mandatory server-side verification via GetInfoAsync.
            // Never report sign-in success unless MiHoYo's server confirms is_sign == true.
            Response<SignInRewardInfo> verifyResponse = await signInClient.GetInfoAsync(userAndUid, token).ConfigureAwait(false);
            if (ResponseValidator.TryValidateWithoutUINotification(verifyResponse, out SignInRewardInfo? verifiedInfo) && verifiedInfo.IsSign)
            {
                Award? award = await TryGetAwardForDayAsync(signInClient, userAndUid.User, verifiedInfo.TotalSignDay - 1, token).ConfigureAwait(false);
                string confirmedMsg = serverReportedAlreadySigned
                    ? FormatAlreadySignedMessage(verifiedInfo.TotalSignDay, award)
                    : FormatSignedSuccessMessage(verifiedInfo.TotalSignDay, award);

                logger.LogInformation(
                    "Verified server-side sign-in for uid {Uid}: is_sign=true, total_sign_day={TotalSignDay}, award={Award}x{Count}",
                    userAndUid.Uid.Value,
                    verifiedInfo.TotalSignDay,
                    award?.Name,
                    award?.Count);

                if (showNotification && (!serverReportedAlreadySigned || showAlreadySignedNotification))
                {
                    messenger.Send(InfoBarMessage.Success(confirmedMsg));
                }

                SignInStatus confirmedStatus = new(
                    IsRequestSucceeded: true,
                    IsSignedIn: true,
                    WasAlreadySignedIn: serverReportedAlreadySigned,
                    FirstBind: verifiedInfo.FirstBind,
                    TotalSignDay: verifiedInfo.TotalSignDay,
                    SignCountMissed: verifiedInfo.SignCountMissed,
                    Today: verifiedInfo.Today,
                    AwardName: award?.Name,
                    AwardCount: award?.Count ?? 0,
                    Message: confirmedMsg);
                signInStateCache.Set(userAndUid.Uid.Value, confirmedStatus);
                messenger.Send(new SignInStatusChangedMessage(userAndUid, confirmedStatus));
                return confirmedStatus;
            }

            logger.LogWarning(
                "SignAsync returned retcode={SignRetCode} for uid {Uid}, but GetInfoAsync verification did not confirm is_sign=true (verifyRetCode={VerifyRetCode}, isSign={IsSign})",
                resultResponse.ReturnCode,
                userAndUid.Uid.Value,
                verifyResponse.ReturnCode,
                verifyResponse.Data?.IsSign);

            const string unverifiedMessage = "米游社签到请求未报错，但服务端核验仍显示今日未签到（可能触发风控拦截），请在网页签到页面手动确认。";
            if (showNotification)
            {
                messenger.Send(InfoBarMessage.Warning(unverifiedMessage));
            }

            if (fallbackToWebView2)
            {
                await FallbackToWebView2SignInAsync().ConfigureAwait(false);
            }

            return new(
                IsRequestSucceeded: false,
                IsSignedIn: false,
                WasAlreadySignedIn: false,
                FirstBind: verifyResponse.Data?.FirstBind ?? false,
                TotalSignDay: verifyResponse.Data?.TotalSignDay ?? 0,
                SignCountMissed: verifyResponse.Data?.SignCountMissed ?? 0,
                Today: verifyResponse.Data?.Today,
                AwardName: null,
                AwardCount: 0,
                Message: unverifiedMessage);
        }
    }

    public async ValueTask<bool> ClaimResignInRewardAsync(UserAndUid userAndUid, CancellationToken token = default)
    {
        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            ISignInClient signInClient = scope.ServiceProvider
                .GetRequiredService<IOverseaSupportFactory<ISignInClient>>()
                .Create(userAndUid.IsOversea);

            Response<SignInResult> resultResponse = await signInClient.ReSignAsync(userAndUid, token).ConfigureAwait(false);
            if (ResponseValidator.TryValidateWithoutUINotification(resultResponse, out SignInResult? signInResult) && !signInResult.IsRiskBlocked)
            {
                return true;
            }

            string message = resultResponse.Message;

            if (resultResponse.ReturnCode is (int)KnownReturnCode.ResignQuotaUsedUp or (int)KnownReturnCode.PleaseSignInFirst or (int)KnownReturnCode.NoAvailableResignDate)
            {
                messenger.Send(InfoBarMessage.Error(message));
                return false;
            }

            if (resultResponse.ReturnCode is (int)KnownReturnCode.NotEnoughCoin)
            {
                message = SH.ViewModelSignInReSignInNotEnoughCoinMessage;
                messenger.Send(InfoBarMessage.Error(message));
                return false;
            }

            if (string.IsNullOrEmpty(message))
            {
                message = $"RiskCode: {resultResponse.Data?.RiskCode}";
            }

            messenger.Send(InfoBarMessage.Error(SH.FormatServiceReSignInClaimRewardFailed(message)));
            await FallbackToWebView2SignInAsync().ConfigureAwait(false);
            return false;
        }
    }

    public ValueTask OpenWebView2SignInAsync()
    {
        return FallbackToWebView2SignInAsync();
    }

    private static async ValueTask<Award?> TryGetAwardForDayAsync(ISignInClient signInClient, Model.Entity.User user, int zeroBasedDayIndex, CancellationToken token)
    {
        try
        {
            Response<Reward> rewardResponse = await signInClient.GetRewardAsync(user, token).ConfigureAwait(false);
            if (ResponseValidator.TryValidateWithoutUINotification(rewardResponse, out Reward? reward) && !reward.Awards.IsDefaultOrEmpty)
            {
                int index = Math.Clamp(zeroBasedDayIndex, 0, reward.Awards.Length - 1);
                return reward.Awards[index];
            }
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch
        {
            // Reward preview is best-effort; sign-in verification does not depend on it.
        }

        return null;
    }

    private static string FormatSignedSuccessMessage(int totalSignDay, Award? award)
    {
        return award is not null
            ? $"米游社签到成功：{award.Name}×{award.Count}（本月累计 {totalSignDay} 天）"
            : $"米游社签到成功（本月累计 {totalSignDay} 天）";
    }

    private static string FormatAlreadySignedMessage(int totalSignDay, Award? award)
    {
        return award is not null
            ? $"今日已签到 · 本月累计 {totalSignDay} 天（今日奖励：{award.Name}×{award.Count}）"
            : $"今日已签到 · 本月累计 {totalSignDay} 天";
    }

    private static string FormatPendingSignMessage(int totalSignDay, Award? award)
    {
        return award is not null
            ? $"今日未签到 · 本月累计 {totalSignDay} 天（今日可领：{award.Name}×{award.Count}）"
            : $"今日未签到 · 本月累计 {totalSignDay} 天";
    }

    private async ValueTask FallbackToWebView2SignInAsync()
    {
        await taskContext.SwitchToMainThreadAsync();

        if (currentXamlWindowReference.XamlRoot is not { } xamlRoot)
        {
            return;
        }

        MiHoYoJSBridgeWebView2ContentProvider provider = new()
        {
            SourceProvider = new SignInJSBridgeUriSourceProvider(),
        };

        ShowWebView2WindowAction.Show(provider, xamlRoot);
    }
}