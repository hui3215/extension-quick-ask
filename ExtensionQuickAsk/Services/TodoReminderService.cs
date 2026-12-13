using System;
using System.Threading;
using System.Threading.Tasks;
using ExtensionQuickAsk.Core.Models;
using ExtensionQuickAsk.Core.Storage;

namespace ExtensionQuickAsk.Services;

internal sealed partial class TodoReminderService : IDisposable
{
    private readonly ITodoRepository _repository;
    private readonly Func<GlobalChatSettings> _settingsAccessor;
    private readonly Action? _onReminded;
    private readonly CancellationTokenSource _cts = new();
    private readonly Task _loopTask;
    private bool _disposed;

    public TodoReminderService(
        ITodoRepository repository,
        Func<GlobalChatSettings> settingsAccessor,
        Action? onReminded = null)
    {
        _repository = repository;
        _settingsAccessor = settingsAccessor;
        _onReminded = onReminded;
        _loopTask = Task.Run(() => RunLoopAsync(_cts.Token));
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
            _cts.Cancel();
            _loopTask.Wait(TimeSpan.FromSeconds(1));
        }
        catch
        {
            // Ignore cancellation/timeout during shutdown
        }
        finally
        {
            _cts.Dispose();
        }
    }

    private async Task RunLoopAsync(CancellationToken cancellationToken)
    {
        try
        {
            // Initial lightweight check shortly after startup
            await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken).ConfigureAwait(false);
            CheckAndNotifyDueTodos();

            using var timer = new PeriodicTimer(TimeSpan.FromSeconds(60));
            while (await timer.WaitForNextTickAsync(cancellationToken).ConfigureAwait(false))
            {
                CheckAndNotifyDueTodos();
            }
        }
        catch (OperationCanceledException)
        {
            // Expected on Dispose
        }
    }

    private void CheckAndNotifyDueTodos()
    {
        try
        {
            var settings = _settingsAccessor();
            if (!settings.EnableTodoReminders)
            {
                return;
            }

            var nowUtc = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            var dueItems = _repository.GetDueUnremindedTodos(nowUtc);
            if (dueItems.Count == 0)
            {
                return;
            }

            foreach (var todo in dueItems)
            {
                DesktopNotificationService.NotifyTodoReminder(todo, settings);
                _repository.MarkTodoReminded(todo.Id);
            }

            _onReminded?.Invoke();
        }
        catch
        {
            // Keep background reminder loop resilient
        }
    }
}
