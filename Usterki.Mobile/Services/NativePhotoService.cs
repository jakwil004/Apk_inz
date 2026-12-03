using System;
using System.Collections.Generic;
using System.Text;
using Microsoft.Maui.ApplicationModel;
using Microsoft.Maui.Media;
using Microsoft.Maui.Storage;
using Usterki.Client.Photos;

namespace Usterki.Mobile.Services;

public sealed class NativePhotoService
{
    private readonly SemaphoreSlim _pickerGate = new(1, 1);

    public async Task<PhotoContent?> SelectAsync(
        bool useCamera,
        CancellationToken cancellationToken = default)
    {
        if (!await _pickerGate.WaitAsync(
                0,
                cancellationToken))
        {
            throw new PhotoSelectionException(
                "Okno wyboru zdjęcia jest już otwarte.");
        }

        try
        {
            cancellationToken.ThrowIfCancellationRequested();

            var file =
                await MainThread.InvokeOnMainThreadAsync<FileResult?>(
                    async () =>
                    {
                        var options = new MediaPickerOptions
                        {
                            Title = "Zdjęcie usterki",
                            SelectionLimit = 1,
                            MaximumWidth = 1920,
                            MaximumHeight = 1920,
                            CompressionQuality = 85,
                            RotateImage = true,
                            PreserveMetaData = false
                        };

                        if (useCamera)
                        {
                            if (!MediaPicker.Default.IsCaptureSupported)
                            {
                                throw new FeatureNotSupportedException(
                                    "Aparat nie jest dostępny.");
                            }

                            return await MediaPicker.Default
                                .CapturePhotoAsync(options);
                        }

                        var files = await MediaPicker.Default
                            .PickPhotosAsync(options);

                        if (files.Count > 1)
                        {
                            throw new PhotoSelectionException(
                                "Wybierz jedno zdjęcie naraz.");
                        }

                        return files.FirstOrDefault();
                    });

            cancellationToken.ThrowIfCancellationRequested();

            if (file is null)
            {
                return null;
            }

            await using var stream = await file.OpenReadAsync();

            return await PhotoContent.ReadAsync(
                stream,
                cancellationToken);
        }
        catch (PermissionException exception)
        {
            throw new PhotoSelectionException(
                "Brak wymaganych uprawnień. " +
                "Możesz je zmienić w ustawieniach aplikacji.",
                canOpenSettings: true,
                innerException: exception);
        }
        catch (FeatureNotSupportedException exception)
        {
            throw new PhotoSelectionException(
                "Na tym urządzeniu nie można uruchomić " +
                "wybranej funkcji aparatu lub galerii.",
                innerException: exception);
        }
        finally
        {
            _pickerGate.Release();
        }
    }

    public Task OpenSettingsAsync()
    {
        return MainThread.InvokeOnMainThreadAsync(
            () => AppInfo.Current.ShowSettingsUI());
    }
}

public sealed class PhotoSelectionException : Exception
{
    public bool CanOpenSettings { get; }

    public PhotoSelectionException(
        string message,
        bool canOpenSettings = false,
        Exception? innerException = null)
        : base(message, innerException)
    {
        CanOpenSettings = canOpenSettings;
    }
}