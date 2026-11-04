// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System.Net;

using Microsoft.VisualStudio.TestTools.UnitTesting;
using MouseWithoutBorders.Class;

namespace MouseWithoutBorders.UnitTests;

[TestClass]
public sealed class LastSuccessfulAddressCacheTests
{
    [TestMethod]
    public void RememberedAddressIsAvailableCaseInsensitively()
    {
        var cache = new LastSuccessfulAddressCache();
        IPAddress address = IPAddress.Parse("192.168.1.116");

        cache.Remember("VK-PC", address);

        Assert.IsTrue(cache.TryGet("vk-pc", out IPAddress? actual));
        Assert.AreEqual(address, actual);
    }

    [TestMethod]
    public void ForgottenAddressIsNotReturned()
    {
        var cache = new LastSuccessfulAddressCache();
        cache.Remember("VK-PC", IPAddress.Parse("192.168.1.116"));

        Assert.IsTrue(cache.Forget("VK-PC"));
        Assert.IsFalse(cache.TryGet("VK-PC", out _));
    }
}
