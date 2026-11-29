namespace Moinsearch.Cli;

/// <summary>
/// コマンドライン引数の解析結果の種別。
/// </summary>
internal enum CommandMode
{
    /// <summary>検索を実行する。</summary>
    Search,

    /// <summary>指定ページの本文を取得する。</summary>
    Get,

    /// <summary>パスワードを確認してWindows Credential Managerに登録する。</summary>
    AuthSet,

    /// <summary>ページキャッシュを削除する。</summary>
    CacheClear,

    /// <summary>GitHub Releasesから最新版を確認して更新する。</summary>
    SelfUpdate,

    /// <summary>使い方を表示して正常終了する。</summary>
    Help,

    /// <summary>バージョンを表示して正常終了する。</summary>
    Version,

    /// <summary>引数エラー。使い方を表示してエラー終了する。</summary>
    Error,
}

/// <summary>
/// コマンドライン引数の解析結果。
/// </summary>
internal sealed record ParsedArguments(
    CommandMode Mode,
    string? SearchTerm = null,
    string? PageUrl = null,
    string? ErrorMessage = null,
    bool RefreshCache = false,
    bool NoCache = false);

/// <summary>
/// moinsearch のコマンドライン引数を解析する。
/// 対応するコマンドは search / get / auth set / cache clear / self-update。
/// </summary>
internal static class CommandLineParser
{
    public static ParsedArguments Parse(string[] args)
    {
        if (args is ["--version"])
        {
            return new ParsedArguments(CommandMode.Version);
        }

        if (args.Any(a => a is "--help" or "-h"))
        {
            return new ParsedArguments(CommandMode.Help);
        }

        if (args.Length == 0)
        {
            return new ParsedArguments(CommandMode.Error, ErrorMessage: "コマンドと引数を指定してください。");
        }

        if (args is ["self-update"])
        {
            return new ParsedArguments(CommandMode.SelfUpdate);
        }

        if (args is ["cache", "clear"])
        {
            return new ParsedArguments(CommandMode.CacheClear);
        }

        if (args[0] == "get")
        {
            if (args.Length is not 2 and not 3)
            {
                return new ParsedArguments(CommandMode.Error, ErrorMessage: "get の指定が正しくありません。");
            }

            var optionBeforePageUrl = args.Length == 3 && IsGetCacheOption(args[1]);
            var optionAfterPageUrl = args.Length == 3 && IsGetCacheOption(args[2]);
            if (args.Length == 3 && optionBeforePageUrl == optionAfterPageUrl)
            {
                return new ParsedArguments(
                    CommandMode.Error,
                    ErrorMessage: "get のオプションは --refresh または --no-cache を指定してください。");
            }

            if (args.Length == 2 && IsGetCacheOption(args[1]))
            {
                return new ParsedArguments(CommandMode.Error, ErrorMessage: "ページURLを指定してください。");
            }

            var pageUrl = optionBeforePageUrl ? args[2] : args[1];
            if (pageUrl.StartsWith("--", StringComparison.Ordinal))
            {
                return new ParsedArguments(
                    CommandMode.Error,
                    ErrorMessage: "get のオプションは --refresh または --no-cache を指定してください。");
            }

            if (string.IsNullOrWhiteSpace(pageUrl))
            {
                return new ParsedArguments(CommandMode.Error, ErrorMessage: "ページURLが空です。");
            }

            var cacheOption = optionBeforePageUrl ? args[1] : optionAfterPageUrl ? args[2] : null;
            return new ParsedArguments(
                CommandMode.Get,
                PageUrl: pageUrl,
                RefreshCache: cacheOption == "--refresh",
                NoCache: cacheOption == "--no-cache");
        }

        if (args.Length != 2)
        {
            return new ParsedArguments(CommandMode.Error, ErrorMessage: "コマンドの指定が正しくありません。");
        }

        if (args[0] == "auth" && args[1] == "set")
        {
            return new ParsedArguments(CommandMode.AuthSet);
        }

        if (args[0] == "search")
        {
            if (string.IsNullOrWhiteSpace(args[1]))
            {
                return new ParsedArguments(CommandMode.Error, ErrorMessage: "検索語が空です。空白だけの検索語は指定できません。");
            }

            return new ParsedArguments(CommandMode.Search, SearchTerm: args[1]);
        }

        return new ParsedArguments(
            CommandMode.Error,
            ErrorMessage: "コマンドは search、get、auth set、cache clear、または self-update を指定してください。従来の moinsearch <検索語> 形式は廃止されました。");
    }

    private static bool IsGetCacheOption(string argument) => argument is "--refresh" or "--no-cache";
}
