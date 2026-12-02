using System;
using System.Linq;
using System.Net;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Logging.Abstractions;
using Newtonsoft.Json;
using Nito.AsyncEx;
using SteamAuthentication.Exceptions;
using SteamAuthentication.LogicModels;
using SteamAuthentication.Models;

namespace TradeOnSda.Data;

public class SdaWithCredentials
{
    private readonly SdaManager _sdaManager;
    private readonly CancellationTokenSource _accountCancellation = new();
    private readonly AsyncLock _sessionLock = new();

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

        Task.Run(AutoConfirmWorkingLoop, _accountCancellation.Token);
    }

    internal void StopAutoConfirm() => _accountCancellation.Cancel();

    internal async Task<SdaConfirmation[]> FetchConfirmationsWithReLoginAsync()
    {
        var cancellationToken = _accountCancellation.Token;
        cancellationToken.ThrowIfCancellationRequested();
        var account = SteamGuardAccount;
        var previousMaFile = account.MaFile;

        try
        {
            return await account.FetchConfirmationAsync(cancellationToken);
        }
        catch (RequestException e) when (e.HttpStatusCode == HttpStatusCode.Unauthorized)
        {
            var error = await ReLoginAsync(previousMaFile, cancellationToken);
            if (error != null)
                throw new RequestException($"Cannot renew the Steam session. {error}", e.HttpStatusCode, null, e);

            return await SteamGuardAccount.FetchConfirmationAsync(cancellationToken);
        }
    }

    internal Task<string?> ReLoginAsync() => ReLoginAsync(SteamGuardAccount.MaFile, _accountCancellation.Token);

    private async Task<string?> ReLoginAsync(SteamMaFile previousMaFile, CancellationToken cancellationToken)
    {
        using var releaser = await _sessionLock.LockAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        var account = SteamGuardAccount;
        if (ReferenceEquals(account.MaFile, previousMaFile))
        {
            var username = account.MaFile.AccountName;
            var password = Credentials.Password;
            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrEmpty(password))
                return "The saved Steam username or password is missing.";

            var result = await account.LoginAgainAsync(username, password, cancellationToken);
            if (result != null)
                return result;

            cancellationToken.ThrowIfCancellationRequested();
            await _sdaManager.SaveMaFile(account);
        }

        return null;
    }

    internal async Task UpdateProxyAsync(IWebProxy? proxy, string? proxyString)
    {
        var cancellationToken = _accountCancellation.Token;
        using var releaser = await _sessionLock.LockAsync(cancellationToken);
        cancellationToken.ThrowIfCancellationRequested();
        SteamGuardAccount = new SteamGuardAccount(SteamGuardAccount.MaFile,
            new SteamRestClient(proxy), new SimpleSteamTime(), NullLogger<SteamGuardAccount>.Instance);
        Credentials.ProxyString = proxyString;
        Credentials.Proxy = proxy;
    }

    private async Task AutoConfirmWorkingLoop()
    {
        var cancellationToken = _accountCancellation.Token;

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

        var previousMaFile = SteamGuardAccount.MaFile;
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
                    var result = await ReLoginAsync(previousMaFile, cancellationToken);
                    if (result != null)
                        await Task.Delay(SdaSettings.AutoConfirmDelay * 5, cancellationToken);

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
