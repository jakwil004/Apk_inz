using System.ComponentModel.DataAnnotations;
using System.Net;
using Microsoft.AspNetCore.Components;
using Usterki.Client;
using Usterki.Contracts.Auth;

namespace Usterki.Admin.Services;

public abstract class AdminPageBase : ComponentBase, IDisposable
{
    [Inject] protected AuthSession Session { get; set; } = default!;
    [Inject] protected NavigationManager Navigation { get; set; } = default!;
    [Inject] private ILogger<AdminPageBase> Logger { get; set; } = default!;

    private readonly CancellationTokenSource _lifetime = new();
    protected bool Disposed { get; private set; }
    protected bool Busy { get; private set; }
    protected bool Unavailable { get; set; }
    protected bool WriteUncertain { get; set; }
    protected bool CheckedAfterUncertain { get; set; }
    protected string? Error { get; set; }
    protected string? Message { get; set; }

    protected OrganizationMembershipResponse? ManagedOrganization(Guid id) =>
        Session.User?.Organizations.FirstOrDefault(item =>
            item.OrganizationId == id && item.Role is "Owner" or "Manager");

    protected async Task RunAsync(Func<CancellationToken, Task> action)
    {
        if (Busy || Disposed)
            return;

        Busy = true;
        Error = null;
        Message = null;

        try
        {
            await action(_lifetime.Token);
        }
        catch (Exception) when (Disposed)
        {
        }
        catch (SessionExpiredException)
        {
            Navigation.NavigateTo("/login", replace: true);
        }
        catch (ApiWriteUncertainException)
        {
            WriteUncertain = true;
            CheckedAfterUncertain = false;
            Error = "Nie udało się potwierdzić zapisu. Operacja mogła się powieść. " +
                    "Sprawdź jej wynik przed ponowieniem.";
        }
        catch (ApiRequestException exception)
            when (exception.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.NotFound)
        {
            Unavailable = true;
            Error = "Dane są niedostępne albo nie masz uprawnień do tej operacji.";
        }
        catch (ApiRequestException exception)
        {
            Error = Message is not null
                ? "Zapis został potwierdzony, ale odświeżenie widoku się nie powiodło."
                : exception.StatusCode switch
                {
                    HttpStatusCode.Conflict => "Operacja jest w konflikcie z istniejącymi danymi. " +
                        "Sprawdź, czy wpis już istnieje, i odśwież widok.",
                    HttpStatusCode.BadRequest => "Sprawdź poprawność danych formularza.",
                    HttpStatusCode.TooManyRequests => "Zbyt wiele operacji. Odczekaj chwilę.",
                    _ => "API nie mogło wykonać operacji. Spróbuj ponownie później."
                };
        }
        catch (ValidationException exception)
        {
            Error = exception.Message;
        }
        catch (HttpRequestException)
        {
            Error = "Nie udało się połączyć z API. Sprawdź, czy serwer działa.";
        }
        catch (OperationCanceledException)
        {
            Error = "Przekroczono czas oczekiwania na odpowiedź.";
        }
        catch (Exception exception)
        {
            Logger.LogError(exception, "Błąd operacji panelu administracyjnego.");
            Error = "Nie udało się wykonać operacji. Odśwież widok.";
        }
        finally
        {
            if (!Disposed)
                Busy = false;
        }
    }

    protected void MarkChecked()
    {
        if (WriteUncertain)
            CheckedAfterUncertain = true;
    }

    protected void AllowWriteAfterChecking()
    {
        if (Busy || !CheckedAfterUncertain)
            return;

        WriteUncertain = false;
        CheckedAfterUncertain = false;
        Error = null;
    }

    public virtual void Dispose()
    {
        Disposed = true;
        _lifetime.Cancel();
        _lifetime.Dispose();
    }
}
