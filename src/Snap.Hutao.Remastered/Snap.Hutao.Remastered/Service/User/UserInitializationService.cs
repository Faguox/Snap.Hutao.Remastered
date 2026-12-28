// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.
// Copyright (c) Snap Hutao RP. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.Core.DependencyInjection.Abstraction;
using Snap.Hutao.Remastered.Model.Entity.Extension;
using Snap.Hutao.Remastered.UI.Xaml.Data;
using Snap.Hutao.Remastered.ViewModel.User;
using Snap.Hutao.Remastered.Web.Hoyolab;
using Snap.Hutao.Remastered.Web.Hoyolab.Bbs.User;
using Snap.Hutao.Remastered.Web.Hoyolab.Passport;
using Snap.Hutao.Remastered.Web.Hoyolab.Takumi.Binding;
using Snap.Hutao.Remastered.Web.Response;
using System.Diagnostics;

namespace Snap.Hutao.Remastered.Service.User;

[Service(ServiceLifetime.Singleton, typeof(IUserInitializationService))]
public sealed partial class UserInitializationService : IUserInitializationService
{
    private readonly IUserFingerprintService userFingerprintService;
    private readonly IProfilePictureService profilePictureService;
    private readonly IServiceProvider serviceProvider;
    private readonly ITaskContext taskContext;
    private readonly IAutoSignInService autoSignInService;
    private readonly ILogger<UserInitializationService> logger;

    [GeneratedConstructor]
    public partial UserInitializationService(IServiceProvider serviceProvider);

    public ValueTask<ViewModel.User.User> ResumeUserAsync(Model.Entity.User entity, CancellationToken token = default)
    {
        ViewModel.User.User user = ViewModel.User.User.From(entity, serviceProvider);
        return ResumeUserAsync(user, token);
    }

    public async ValueTask<ViewModel.User.User> ResumeUserAsync(ViewModel.User.User user, CancellationToken token = default)
    {
        if (await InitializeUserAsync(user, token).ConfigureAwait(false) is InitializationResult.Failed)
        {
            await taskContext.SwitchToMainThreadAsync();
            token.ThrowIfCancellationRequested();
            if (user.IsInitialized)
            {
                // Another attempt recovered the account while this one was failing.
                return user;
            }

            user.UserInfo = new()
            {
                Uid = SH.ModelBindingUserInitializationFailed,
                Nickname = SH.ModelBindingUserInitializationFailed,
            };

            user.UserGameRoles = new AdvancedCollectionView<UserGameRole>([]);
        }

        return user;
    }

    public async ValueTask<ViewModel.User.User?> CreateUserFromInputCookieOrDefaultAsync(InputCookie inputCookie, CancellationToken token = default)
    {
        // 这里只负责创建实体用户，稍后在用户服务中保存到数据库
        (Cookie cookie, bool isOversea, string? deviceFp) = inputCookie;
        Model.Entity.User entity = Model.Entity.User.From(cookie, isOversea);
        entity.TryUpdateFingerprint(deviceFp);

        if (entity.Aid is not null && entity.Mid is not null)
        {
            ViewModel.User.User user = ViewModel.User.User.From(entity, serviceProvider);
            bool initialized = await InitializeUserAsync(user, token).ConfigureAwait(false) is InitializationResult.Succeeded;

            return initialized ? user : null;
        }

        return null;
    }

    private static async ValueTask<bool> TryRefreshCredentialsAsync(IServiceProvider serviceProvider, ViewModel.User.User user, OptimisticVersionToken credentialVersion, CancellationToken token)
    {
        bool isOversea = user.IsOversea;
        Cookie? lToken = user.LToken;
        Cookie? cookieToken = user.CookieToken;
        bool refreshLToken = lToken is null || (!isOversea && !lToken.TryGetLToken(false, out _));
        bool refreshCookieToken = cookieToken is null || (!isOversea && !cookieToken.TryGetCookieToken(false, out _))
            || user.Entity.CookieTokenLastUpdateTime <= DateTimeOffset.UtcNow - TimeSpan.FromDays(1);
        if (!refreshLToken && !refreshCookieToken)
        {
            return true;
        }

        string? accountId = user.Entity.Aid;
        string? mid = user.Entity.Mid;
        if (string.IsNullOrEmpty(accountId) || string.IsNullOrEmpty(mid))
        {
            if (!credentialVersion.IsCurrent)
            {
                return false;
            }

            user.IsCookieInvalid = true;
            return false;
        }

        IPassportClient passportClient = serviceProvider
            .GetRequiredService<IOverseaSupportFactory<IPassportClient>>()
            .Create(isOversea);

        if (refreshLToken)
        {
            Response<LTokenWrapper> response = await passportClient.GetLTokenBySTokenAsync(user.Entity, token).ConfigureAwait(false);
            if (!credentialVersion.IsCurrent)
            {
                return false;
            }

            if (!ResponseValidator.TryValidate(response, serviceProvider, out LTokenWrapper? result))
            {
                user.IsCookieInvalid |= ((KnownReturnCode)response.ReturnCode).IsAuthenticationFailure();
                return false;
            }

            lToken = Cookie.FromLToken(accountId, mid, result.LToken, isOversea);
        }

        DateTimeOffset? refreshedAt = null;
        if (refreshCookieToken)
        {
            Response<UidCookieToken> response = await passportClient.GetCookieAccountInfoBySTokenAsync(user.Entity, token).ConfigureAwait(false);
            if (!credentialVersion.IsCurrent)
            {
                return false;
            }

            if (!ResponseValidator.TryValidate(response, serviceProvider, out UidCookieToken? result))
            {
                user.IsCookieInvalid |= ((KnownReturnCode)response.ReturnCode).IsAuthenticationFailure();
                return false;
            }

            cookieToken = Cookie.FromCookieToken(accountId, mid, result.CookieToken, isOversea);
            refreshedAt = DateTimeOffset.UtcNow;
        }

        token.ThrowIfCancellationRequested();
        if (!credentialVersion.IsCurrent)
        {
            return false;
        }

        user.LToken = lToken;
        user.CookieToken = cookieToken;
        if (refreshedAt is { } timestamp)
        {
            user.Entity.CookieTokenLastUpdateTime = timestamp;
        }

        user.NeedDbUpdateAfterResume = true;
        return true;
    }

    private async ValueTask<bool> TrySetUserUserInfoAsync(IServiceProvider serviceProvider, ViewModel.User.User user, OptimisticVersionToken credentialVersion, CancellationToken token)
    {
        IUserClient userClient = serviceProvider
            .GetRequiredService<IOverseaSupportFactory<IUserClient>>()
            .Create(user.IsOversea);

        Response<UserFullInfoWrapper> response = await userClient
            .GetUserFullInfoAsync(user.Entity, token)
            .ConfigureAwait(false);

        // An existing account is already bound to UserView. Its PropertyChanged
        // handlers update XAML controls synchronously on the publishing thread.
        await taskContext.SwitchToMainThreadAsync();
        token.ThrowIfCancellationRequested();

        // The account may already belong to a newer cookie. This response describes the
        // credential that was replaced, so it must not invalidate the recovered account.
        if (!credentialVersion.IsCurrent)
        {
            return false;
        }

        if (ResponseValidator.TryValidate(response, serviceProvider, out UserFullInfoWrapper? wrapper))
        {
            user.UserInfo = wrapper.UserInfo;
            return true;
        }

        user.IsCookieInvalid |= ((KnownReturnCode)response.ReturnCode).IsAuthenticationFailure();

        user.UserInfo = new()
        {
            Uid = SH.ModelBindingUserInitializationFailed,
            Nickname = SH.ModelBindingUserInitializationFailed,
        };

        // Oversea accounts keep going to the game role request for a transient failure,
        // but a rejected cookie has no chance to produce a role list at all.
        return user.IsOversea && !user.IsCookieInvalid;
    }

    private async ValueTask<bool> TrySetUserUserGameRolesAsync(IServiceProvider serviceProvider, ViewModel.User.User user, OptimisticVersionToken credentialVersion, CancellationToken token)
    {
        BindingClient bindingClient = serviceProvider.GetRequiredService<BindingClient>();

        Response<ListWrapper<UserGameRole>> userGameRolesResponse = await bindingClient
            .GetUserGameRolesOverseaAwareAsync(user.Entity, token)
            .ConfigureAwait(false);

        if (ResponseValidator.TryValidate(userGameRolesResponse, serviceProvider, out ListWrapper<UserGameRole>? wrapper))
        {
            await taskContext.SwitchToMainThreadAsync();
            token.ThrowIfCancellationRequested();

            if (!credentialVersion.IsCurrent)
            {
                return false;
            }

            user.UserGameRoles = wrapper.List.AsAdvancedCollectionView();
            return true;
        }

        if (!credentialVersion.IsCurrent)
        {
            return false;
        }

        user.IsCookieInvalid |= ((KnownReturnCode)userGameRolesResponse.ReturnCode).IsAuthenticationFailure();
        return false;
    }

    private async ValueTask<InitializationResult> InitializeUserAsync(ViewModel.User.User user, CancellationToken token = default)
    {
        if (user.IsInitialized)
        {
            // Prevent multiple initialization.
            return InitializationResult.Succeeded;
        }

        // Requests issued by this attempt can outlive the credentials they were sent with.
        // A response that arrives after the user supplied a new cookie belongs to the
        // replaced credential and must not touch the account.
        OptimisticVersionToken credentialVersion = user.CredentialVersion;

        if (user.IsCookieInvalid)
        {
            // The stored cookie was already rejected. Only a newly supplied cookie — which
            // clears this flag — can make another request meaningful.
            return SupersededOrFailed(credentialVersion);
        }

        if (user.SToken is null)
        {
            if (!credentialVersion.IsCurrent)
            {
                return InitializationResult.Superseded;
            }

            // Without a login token the account can never be resumed by retrying.
            user.IsCookieInvalid = true;
            return InitializationResult.Failed;
        }

        long totalStart = Stopwatch.GetTimestamp();
        logger.LogInformation("User initialization started (IsOversea={IsOversea})", user.IsOversea);

        using (IServiceScope scope = serviceProvider.CreateScope())
        {
            IServiceProvider serviceProvider = scope.ServiceProvider;

            long stageStart = Stopwatch.GetTimestamp();
            logger.LogInformation("User init stage [RefreshCredentials] starting");
            if (!await TryRefreshCredentialsAsync(serviceProvider, user, credentialVersion, token).ConfigureAwait(false))
            {
                logger.LogWarning("User init stage [RefreshCredentials] failed in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(stageStart).TotalMilliseconds);
                return SupersededOrFailed(credentialVersion);
            }

            logger.LogInformation("User init stage [RefreshCredentials] succeeded in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(stageStart).TotalMilliseconds);

            stageStart = Stopwatch.GetTimestamp();
            logger.LogInformation("User init stage [GetUserFullInfo] starting");
            if (!await TrySetUserUserInfoAsync(serviceProvider, user, credentialVersion, token).ConfigureAwait(false))
            {
                logger.LogWarning("User init stage [GetUserFullInfo] failed in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(stageStart).TotalMilliseconds);
                return SupersededOrFailed(credentialVersion);
            }

            logger.LogInformation("User init stage [GetUserFullInfo] succeeded in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(stageStart).TotalMilliseconds);

            stageStart = Stopwatch.GetTimestamp();
            logger.LogInformation("User init stage [GetUserGameRoles] starting");
            if (!await TrySetUserUserGameRolesAsync(serviceProvider, user, credentialVersion, token).ConfigureAwait(false))
            {
                logger.LogWarning("User init stage [GetUserGameRoles] failed in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(stageStart).TotalMilliseconds);
                return SupersededOrFailed(credentialVersion);
            }

            logger.LogInformation("User init stage [GetUserGameRoles] succeeded in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(stageStart).TotalMilliseconds);
        }

        // Device fingerprint is helpful for subsequent API calls, but a stalled fingerprint
        // endpoint must not block QR login completion indefinitely.
        long fpStart = Stopwatch.GetTimestamp();
        try
        {
            using CancellationTokenSource fpTimeout = CancellationTokenSource.CreateLinkedTokenSource(token);
            fpTimeout.CancelAfter(TimeSpan.FromSeconds(8));
            logger.LogInformation("User init stage [DeviceFingerprint] starting");
            await userFingerprintService.TryInitializeAsync(user, fpTimeout.Token).ConfigureAwait(false);
            logger.LogInformation("User init stage [DeviceFingerprint] finished in {ElapsedMs:F0} ms", Stopwatch.GetElapsedTime(fpStart).TotalMilliseconds);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            logger.LogWarning("User init stage [DeviceFingerprint] timed out after {ElapsedMs:F0} ms; continuing", Stopwatch.GetElapsedTime(fpStart).TotalMilliseconds);
        }

        // Snapshot game roles on the UI thread before publishing initialized state.
        await taskContext.SwitchToMainThreadAsync();
        token.ThrowIfCancellationRequested();
        if (!credentialVersion.IsCurrent)
        {
            // A newer cookie was saved while this attempt was finishing; the flow that
            // supplied it owns the account state from now on.
            return InitializationResult.Superseded;
        }

        UserGameRole[] gameRoles = [.. user.UserGameRoles];
        user.IsCookieInvalid = false;
        user.IsInitialized = true;

        logger.LogInformation(
            "User initialization succeeded in {ElapsedMs:F0} ms (Roles={RoleCount}); scheduling background post-init tasks",
            Stopwatch.GetElapsedTime(totalStart).TotalMilliseconds,
            gameRoles.Length);

        // Profile pictures (Enka + Metadata) and optional auto sign-in must never block
        // the login progress dialog. Run them asynchronously after the account is ready.
        RunPostInitializationAsync(user, gameRoles).SafeForget();
        return InitializationResult.Succeeded;
    }

    private async Task RunPostInitializationAsync(ViewModel.User.User user, UserGameRole[] gameRoles)
    {
        await taskContext.SwitchToBackgroundAsync();

        try
        {
            using CancellationTokenSource pictureTimeout = CancellationTokenSource.CreateLinkedTokenSource(XamlApplicationLifetime.ShutdownToken);
            pictureTimeout.CancelAfter(TimeSpan.FromSeconds(20));
            await profilePictureService.TryInitializeAsync(user, pictureTimeout.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            logger.LogInformation("Background profile picture initialization cancelled or timed out");
        }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Background profile picture initialization failed");
        }

        if (!autoSignInService.IsEnabled)
        {
            return;
        }

        foreach (UserGameRole gameRole in gameRoles)
        {
            if (XamlApplicationLifetime.ShutdownToken.IsCancellationRequested)
            {
                break;
            }

            try
            {
                UserAndUid userAndUid = UserAndUid.From(user.Entity, gameRole.GameUid);
                await autoSignInService.InitializeAsync(userAndUid, XamlApplicationLifetime.ShutdownToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                break;
            }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Background auto sign-in failed");
            }
        }
    }

    private static InitializationResult SupersededOrFailed(OptimisticVersionToken credentialVersion)
    {
        return credentialVersion.IsCurrent ? InitializationResult.Failed : InitializationResult.Superseded;
    }

    private enum InitializationResult
    {
        /// <summary>
        /// The account could not be initialized and stays in its failed state.
        /// </summary>
        Failed,

        /// <summary>
        /// The account is initialized with the credentials this attempt was started with.
        /// </summary>
        Succeeded,

        /// <summary>
        /// The credentials were replaced while this attempt was running. The attempting flow
        /// must not publish its failure over the account the newer credentials now own.
        /// </summary>
        Superseded,
    }
}
