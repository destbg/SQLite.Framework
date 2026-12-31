# Platform Support

Every package exposes the same API and assembly name, so your code does not change between platforms. What changes is which native SQLite gets loaded and a few practical notes per platform. For picking a version floor, see [Choosing a SQLite Version](Choosing%20a%20SQLite%20Version).

## Which SQLite loads where

With the default `SQLite.Framework` package the provider is picked once, when the first database is created.

| Platform | SQLite used |
|---|---|
| Windows | The system `winsqlite3.dll` |
| macOS and Linux | The system `libsqlite3` |
| iOS and Mac Catalyst | The system `libsqlite3`, tied to the OS version |
| Android | Bundled, the package ships its own SQLite |

`SQLite.Framework.Bundled` ships SQLite on every supported platform. With `SQLite.Framework.Base`, initialize your SQLitePCLRaw provider once before creating a database. Call `SQLitePCL.Batteries_V2.Init()` for a bundle or `SQLitePCL.raw.SetProvider` for a standalone provider.

## Windows

The system `winsqlite3.dll` works, but Microsoft treats it as undocumented and internal, so its version is not something you can plan around. Prefer `SQLite.Framework.Bundled` for Windows desktop apps. If you stay on the system SQLite, declare a version floor so a too-old DLL fails fast at open instead of failing later on a query.

## macOS and Linux

Both document the SQLite they ship, so the default package works well. On Linux servers the system SQLite has also measured faster than the bundled one, see [Choosing a SQLite Version](Choosing%20a%20SQLite%20Version).

One Linux packaging note. The .NET library loader looks for the unversioned `libsqlite3.so` name, but on Debian and Ubuntu the runtime package (`libsqlite3-0`) only ships the versioned `libsqlite3.so.0`, so loading fails even though SQLite is installed. The unversioned name comes with the dev package. Install `libsqlite3-dev` on Debian and Ubuntu, `sqlite-devel` on Fedora or `sqlite-dev` on Alpine. Minimal container images may not include SQLite at all, so add the package to the image or switch to `SQLite.Framework.Bundled`, which carries its own native binary.

## iOS and Mac Catalyst

iOS apps use the system SQLite and its version is tied to the iOS version. The framework encodes this in platform attributes. APIs that need a newer SQLite than early iOS versions provide are annotated with `[SupportedOSPlatform("ios...")]`, so the platform-compatibility analyzer warns at build time when your declared minimum iOS is too low for a call. For example, window functions are annotated as needing iOS 13 and the migration runner as needing iOS 15. The warnings mirror the SQLite floor table on the [version page](Choosing%20a%20SQLite%20Version).

At runtime the same rule is enforced by `UseMinimumSqliteVersion`, which checks the loaded SQLite when the connection opens.

## Android

The framework always bundles its own recent SQLite on Android, because apps cannot bind to the C API of the Android system SQLite and the Java route would be far slower. Android therefore never limits your version floor. The .NET 11 Android target requires API level 24 (Android 7). Older .NET targets API level 21 (Android 5).

## .NET MAUI

Use `FileSystem.AppDataDirectory` for the database path and register the database through the [Dependency Injection](Dependency%20Injection) package, as shown in [Getting Started](Getting%20Started).

```csharp
public static class Constants
{
    public const string DatabaseFilename = "AppSQLite.db3";

    public static string DatabasePath =>
        Path.Combine(FileSystem.AppDataDirectory, DatabaseFilename);
}
```

The MAUI sample in the repository requires iOS 15.0, Mac Catalyst 17.0 or Android API 24 and enables `UseWalMode`, `UseGeneratedMaterializers` and `DisableReflectionFallback`, a good starting point for mobile apps. See [Samples](Samples).

## Avalonia

Avalonia has no unified app-data API, so resolve a writable folder per platform yourself. The Avalonia sample uses this pattern:

```csharp
public static string DatabasePath
{
    get
    {
        string folder = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        if (string.IsNullOrEmpty(folder))
        {
            folder = AppContext.BaseDirectory;
        }

        string appFolder = Path.Combine(folder, "SQLite.Framework.Avalonia");
        Directory.CreateDirectory(appFolder);
        return Path.Combine(appFolder, Constants.DatabaseFilename);
    }
}
```

The sample also publishes with Native AOT on desktop, which works with the [Source Generator](Source%20Generator).

## Blazor WebAssembly

SQLite runs in the browser through `SQLite.Framework.Bundled`, whose native bundle includes a `browser-wasm` build. The Blazor sample in the repository shows the full setup. Three things to know:

- Install the wasm tooling once with `dotnet workload install wasm-tools`.
- The browser file system is in-memory, so the database is lost on reload unless you persist it yourself. The sample snapshots the file to `localStorage`. OPFS or IndexedDB are the options for real apps.
- Blazor WebAssembly is single threaded. Use the `*Async` methods everywhere and never block on a lock or `Thread.Sleep`, which would deadlock the page.

## Servers

ASP.NET works with the default package, see the minimal API sample in [Samples](Samples). Turn on WAL mode for concurrent readers alongside a writer, see [Multi-threading](Multi-threading).

## Encryption

Use `SQLite.Framework.Base` with a SQLCipher provider and a native SQLCipher library. If you used the old Cipher package, remove it first. Keep the same database path, passphrase and file settings when you open an existing encrypted file.

For a desktop app, install these packages in the app project.

```bash
dotnet add package SQLite.Framework.Base
dotnet add package SQLitePCLRaw.provider.sqlcipher
```

The provider loads a native library named `sqlcipher`. Ship it with your app or install it on the target system. Use a [community build](https://github.com/sqlcipher/sqlcipher#compiling) or follow the [SQLCipher for .NET setup](https://www.zetetic.net/sqlcipher/sqlcipher-for-dotnet/) for your platform. [SQLCipher 4.21.0](https://github.com/sqlcipher/sqlcipher/releases/tag/v4.21.0) fixes a false corruption error after a schema rollback.

Register the provider once at startup. Override `OnDatabaseConnecting` to set the key on each new connection.

```csharp
using System;
using System.Text;
using SQLite.Framework;
using SQLite.Framework.Extensions;
using SQLitePCL;

raw.SetProvider(new SQLite3Provider_sqlcipher());

string passphrase = Environment.GetEnvironmentVariable("APP_DB_PASSPHRASE")
    ?? throw new InvalidOperationException("Missing database passphrase.");

using EncryptedDatabase db = new("secure.db", passphrase);
await db.ExecuteAsync("CREATE TABLE IF NOT EXISTS Notes (Id INTEGER PRIMARY KEY, Body TEXT)", []);

public sealed class EncryptedDatabase : SQLiteDatabase
{
    private readonly string passphrase;

    public EncryptedDatabase(string path, string passphrase)
        : base(new SQLiteOptionsBuilder(path).Build())
    {
        ArgumentException.ThrowIfNullOrEmpty(passphrase);
        this.passphrase = passphrase;
    }

    protected override void OnDatabaseConnecting()
    {
        if (raw.sqlite3_key(Handle!, Encoding.UTF8.GetBytes(passphrase)) != raw.SQLITE_OK)
        {
            throw new InvalidOperationException("Could not set the database key.");
        }

        if (raw.sqlite3_exec(Handle!, "SELECT count(*) FROM sqlite_master") != raw.SQLITE_OK)
        {
            throw new InvalidOperationException("Could not read the encrypted database.");
        }
    }
}
```

The [native key API](https://www.zetetic.net/sqlcipher/sqlcipher-api/#setting-the-key) keeps the passphrase out of SQL and command logs. SQLCipher checks the key when it first reads a page. Reading the schema makes a wrong key fail as soon as the connection opens.

If the file uses a custom page size or compatibility mode, apply the same [SQLCipher settings](https://www.zetetic.net/sqlcipher/sqlcipher-api/) after `sqlite3_key` and before the schema read.

When you [attach another database](Attached%20Databases), the framework uses its path. It does not run the other database's `OnDatabaseConnecting` override on the main connection.

For an encrypted [backup](Backup), pass another `EncryptedDatabase` to `BackupTo`. The path overload creates a plain `SQLiteDatabase` and skips your override.

```csharp
using EncryptedDatabase backup = new("backup.db", passphrase);
await db.BackupToAsync(backup);
```
