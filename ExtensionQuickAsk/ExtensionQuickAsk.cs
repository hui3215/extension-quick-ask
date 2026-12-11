// Copyright (c) Microsoft Corporation
// The Microsoft Corporation licenses this file to you under the MIT license.
// See the LICENSE file in the project root for more information.

using System;
using System.Runtime.InteropServices;
using System.Threading;
using Microsoft.CommandPalette.Extensions;

namespace ExtensionQuickAsk;

[Guid("2e000230-1d0d-4623-afde-c2aafade4d6c")]
public sealed partial class ExtensionQuickAsk : IExtension, IDisposable
{
    private readonly ManualResetEvent _extensionDisposedEvent;
    private readonly AppServices _services;
    private readonly ExtensionQuickAskCommandsProvider _provider;
    private bool _disposed;

    public ExtensionQuickAsk(ManualResetEvent extensionDisposedEvent)
    {
        _extensionDisposedEvent = extensionDisposedEvent;
        _services = new AppServices();
        _provider = new ExtensionQuickAskCommandsProvider(_services);
    }

    public object? GetProvider(ProviderType providerType)
    {
        return providerType switch
        {
            ProviderType.Commands => _provider,
            _ => null,
        };
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        try
        {
            _provider.Dispose();
            _services.Dispose();
        }
        finally
        {
            _extensionDisposedEvent.Set();
        }
    }
}
