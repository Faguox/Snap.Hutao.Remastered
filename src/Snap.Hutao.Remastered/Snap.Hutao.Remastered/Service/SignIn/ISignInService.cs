// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.ViewModel.User;

namespace Snap.Hutao.Remastered.Service.SignIn;

public interface ISignInService
{
    bool TryGetCachedStatus(string uid, [NotNullWhen(true)] out SignInStatus? status);

    ValueTask<SignInStatus> GetSignInStatusAsync(UserAndUid userAndUid, CancellationToken token = default);

    ValueTask<SignInStatus> ClaimSignInRewardDetailedAsync(UserAndUid userAndUid, bool fallbackToWebView2 = true, bool showNotification = true, bool showAlreadySignedNotification = true, CancellationToken token = default);

    ValueTask<bool> ClaimSignInRewardAsync(UserAndUid userAndUid, bool fallbackToWebView2 = true, CancellationToken token = default);

    ValueTask<bool> ClaimResignInRewardAsync(UserAndUid userAndUid, CancellationToken token = default);

    ValueTask OpenWebView2SignInAsync();
}