using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using SteamAuthentication.Exceptions;
using SteamAuthentication.LogicModels;
using SteamAuthentication.Models;

namespace TradeOnSda.Data;

public class SdaWithCredentials
{
    private readonly SdaManager _sdaManager;
    private readonly CancellationTokenSource _autoConfirmCancellation = new();

    public SteamGuardAccount SteamGuardAccount { get; set; }

    public MaFileCredentials Credentials { get; set; }

    public SdaSettings SdaSettings { get; set; }
    
    public SdaState SdaState { get; }

    public SdaWithCredentials(SteamGuardAccount steamGuardAccount, MaFileCredentials credentials,
        SdaSettings sdaSettings, SdaManager sdaManager)
    {
        _sdaManager = sdaManager;
        SteamGuardAccount = steamGuardAccount;
        Credentials = credentials;
        SdaSettings = sdaSettings;

        SdaState = new SdaState();

        Task.Run(AutoConfirmWorkingLoop, _autoConfirmCancellation.Token);
    }

    internal void StopAutoConfirm() => _autoConfirmCancellation.Cancel();

    private async Task AutoConfirmWorkingLoop()
    {
        var cancellationToken = _autoConfirmCancellation.Token;

        if (SdaSettings.IsEnabledAutoConfirm)
        {
            var initialDelay = TimeSpan.FromMilliseconds(Random.Shared.Next(0, 5001));
            await Task.Delay(initialDelay, cancellationToken);
        }

        while (!cancellationToken.IsCancellationRequested)
            await ProcessAutoConfirmAsync(cancellationToken);
    }

    private async Task ProcessAutoConfirmAsync(CancellationToken cancellationToken)
    {
        if (!SdaSettings.IsEnabledAutoConfirm)
        {
            await Task.Delay(TimeSpan.FromSeconds(10), cancellationToken);
            return;
        }

        try
        {
            var confirmations = (await SteamGuardAccount.FetchConfirmationAsync(cancellationToken))
                .Where(t => t.ConfirmationType is ConfirmationType.MarketSellTransaction
                    or ConfirmationType.Trade or ConfirmationType.Order).ToArray();

            cancellationToken.ThrowIfCancellationRequested();
            if (confirmations.Length > 0)
                await SteamGuardAccount.AcceptConfirmationsAsync(confirmations, cancellationToken);

            await Task.Delay(SdaSettings.AutoConfirmDelay, cancellationToken);
        }
        catch (RequestException e)
        {
            if (e.HttpStatusCode == HttpStatusCode.Unauthorized)
            {
                await Task.Delay(SdaSettings.AutoConfirmDelay, cancellationToken);
                cancellationToken.ThrowIfCancellationRequested();

                try
                {
                    var result =
                        await SteamGuardAccount.LoginAgainAsync(SteamGuardAccount.MaFile.AccountName,
                            Credentials.Password, cancellationToken);

                    if (result != null)
                    {
                        await Task.Delay(SdaSettings.AutoConfirmDelay * 5, cancellationToken);
                        return;
                    }

                    cancellationToken.ThrowIfCancellationRequested();
                    await _sdaManager.SaveMaFile(SteamGuardAccount);
                    return;
                }
                catch (Exception) when (!cancellationToken.IsCancellationRequested)
                {
                    await Task.Delay(SdaSettings.AutoConfirmDelay * 5, cancellationToken);
                    return;
                }
            }

            if (e.HttpStatusCode == HttpStatusCode.TooManyRequests)
            {
                await Task.Delay(3 * SdaSettings.AutoConfirmDelay, cancellationToken);
                return;
            }

            await Task.Delay(SdaSettings.AutoConfirmDelay, cancellationToken);
        }
        catch (Exception) when (!cancellationToken.IsCancellationRequested)
        {
            await Task.Delay(SdaSettings.AutoConfirmDelay, cancellationToken);
        }
    }

    public static async Task<SdaWithCredentials> FromDto(SavedSdaDto dto, SdaManager sdaManager)
    {
        var maFileName = $"MaFiles/{dto.SteamId}.maFile";
        
        if (!sdaManager.FileSystemAdapterProvider.GetAdapter().ExistsFile(maFileName))
            throw new Exception("MaFile not found");

        var maFileContent = await sdaManager.FileSystemAdapterProvider.GetAdapter()
            .ReadFileAsync(maFileName, CancellationToken.None);

        var maFile = JsonConvert.DeserializeObject<SteamMaFile>(maFileContent) ??
                     throw new Exception("SteamMaFile is null");
        
        var proxy = ProxyLogic.ParseWebProxy(dto.ProxyString);

        var steamTime = sdaManager.GlobalSteamTime;

        var sda = new SteamGuardAccount(
            maFile,
            new SteamRestClient(proxy),
            steamTime,
            NullLogger<SteamGuardAccount>.Instance);

        return new SdaWithCredentials(sda, new MaFileCredentials(
                proxy,
                dto.ProxyString,
                dto.Password),
            new SdaSettings(dto.AutoConfirm, dto.AutoConfirmDelay), sdaManager);
    }

    public SavedSdaDto ToDto()
    {
        return new SavedSdaDto(SteamGuardAccount.MaFile.Session.SteamId,
            Credentials.Password,
            Credentials.ProxyString,
            SdaSettings.IsEnabledAutoConfirm,
            SdaSettings.AutoConfirmDelay);
    }
}
