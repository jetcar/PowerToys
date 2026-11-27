// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

namespace MouseWithoutBorders.Class;

// Service and interactive processes share one settings file. New values stay
// portable plaintext, while SYSTEM can import a value written by older builds.
internal sealed class LegacyCompatiblePairingKeyCodec(DpapiPairingKeyCodec legacyCodec) : PairingKeyCodec
{
    public override string Encrypt(string value) => value;

    public override string Decrypt(string value) => IsEncrypted(value) ? legacyCodec.Decrypt(value) : value;
}
