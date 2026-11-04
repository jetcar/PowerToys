// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Collections.Concurrent;
using System.Net;

namespace MouseWithoutBorders.Class;

internal sealed class LastSuccessfulAddressCache
{
    private readonly ConcurrentDictionary<string, IPAddress> addresses = new(StringComparer.OrdinalIgnoreCase);

    internal bool TryGet(string machineName, out IPAddress address) => addresses.TryGetValue(machineName, out address);

    internal void Remember(string machineName, IPAddress address) => addresses[machineName] = address;

    internal bool Forget(string machineName) => addresses.TryRemove(machineName, out _);
}
