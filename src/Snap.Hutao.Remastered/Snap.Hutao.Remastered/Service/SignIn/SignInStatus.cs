// Copyright (c) DGP Studio. All rights reserved.
// Licensed under the MIT license.

using Snap.Hutao.Remastered.ViewModel.User;

namespace Snap.Hutao.Remastered.Service.SignIn;

public sealed record SignInStatus(
    bool IsRequestSucceeded,
    bool IsSignedIn,
    bool WasAlreadySignedIn,
    bool FirstBind,
    int TotalSignDay,
    int SignCountMissed,
    string? Today,
    string? AwardName,
    int AwardCount,
    string Message);

public sealed record SignInStatusChangedMessage(UserAndUid UserAndUid, SignInStatus Status);
