DFCommonLib is a generic utility library used in other projects

Version Change:
* ConfigEncryptor 1.0.0 : New ConfigEncryptor tool package (DFCommonLib.ConfigEncryptor, dotnet tool `dfconfig-encrypt`): key can be read from DFCOMMONLIB_ENCRYPTIONKEY, in-place encryption with `--out` pointing at the input file, publish workflow for the tool, and Templates/encrypt_file.sh no longer echoes or passes the key on the command line. DFCommonLib version is unchanged.
* 1.11.0 : Upgraded dependencies to latest stable versions (JwtBearer 10.0.16/11.0.1, Microsoft.NET.Test.Sdk 18.13.0) and pinned Microsoft.Bcl.Cryptography to a patched version to resolve the NU1903 vulnerability build error.
* 1.10.1 : Version bump for new package deployment.
* 1.10.0 : Updated all PackageReferences to latest stable versions (JwtBearer and Swashbuckle selected per target framework; NUnit 5, Moq 4.21, MySql.Data 26.10.0).
* 1.9.0 : Multi-targeted DFCommonLib for net9.0, net10.0 and net11.0; moved unit tests, TestApp client/server and ConfigEncryptor/ConfigDecryptor tools to net11.0; CI, Docker and VS Code configs now use the .NET 11 SDK.
* 1.7.2 : Refactored encryption to explicit key input across DFCrypt/config, added AppName-scoped env key resolution (<AppName>_EncryptionKey), enhanced ConfigEncryptor file mode (--file, optional --out, encrypted- prefixed output, IsConfigEncrypted=true, output written to file only when --out is specified), updated related tests/encrypted config, and bumped DFCommonLib plus TestApp client/server versions to 1.7.2.
* 1.7.0 : Updated DFCrypt encryption to AES-GCM (authenticated encryption), replaced prior AES-CBC flow, and added explicit encryption key configuration via DFCommonLib_EncryptionKey
* 1.5.9 : Framework for OAuth2 client and server

## ConfigEncryptor tool (dfconfig-encrypt)

`DFCommonLib.ConfigEncryptor` is published as a dotnet tool (command `dfconfig-encrypt`) to the DarkFactorAS GitHub NuGet feed.

### Install

Use a temporary NuGet config so the token is never written to your user-level `NuGet.Config`:

```bash
NUGET_TMP_DIR="$(mktemp -d)"
trap 'rm -rf "$NUGET_TMP_DIR"' EXIT
NUGET_TMP_CONFIG="$NUGET_TMP_DIR/nuget.config"
printf '<?xml version="1.0" encoding="utf-8"?>\n<configuration />\n' > "$NUGET_TMP_CONFIG"
dotnet nuget add source https://nuget.pkg.github.com/DarkFactorAS/index.json \
  --configfile "$NUGET_TMP_CONFIG" \
  --name DarkFactorAS --username <user> --password "$NUGET_TOKEN" \
  --store-password-in-clear-text
dotnet tool install --global DFCommonLib.ConfigEncryptor --configfile "$NUGET_TMP_CONFIG"
rm -rf "$NUGET_TMP_DIR"
```

`NUGET_TOKEN` is a GitHub token with `read:packages`. The temporary config holds it only until the install finishes and is then deleted.

### Usage

```bash
dfconfig-encrypt <key> <value>                          # encrypt a single value
dfconfig-encrypt <key> --file <path> [--out [path]]     # key as argument
dfconfig-encrypt --file <path> [--out [path]]           # key from DFCOMMONLIB_ENCRYPTIONKEY
```

Prefer the environment variable: arguments are visible in process lists and shell history.

* Without `--out` the encrypted JSON is printed to stdout. `--out <path>` writes it to that file; `--out` without a path writes `encrypted-<file name>` next to the input.
* In-place encryption: pass the same path to `--file` and `--out` (`dfconfig-encrypt --file appsettings.json --out appsettings.json`). The file is replaced atomically.

Rules:

* `AppName`, `AppVersion` and `EncryptionKey` stay in cleartext.
* `IsConfigEncrypted` is set to `true`.
* Already-encrypted files are rejected with exit code 1.
* The key and cleartext values are never printed.

### GitHub Actions (shared Infrastructure deploy workflow)

Add this step after the config file has been written:

```yaml
- name: Encrypt config
  if: inputs.encrypt_config
  uses: actions/setup-dotnet@v4
  with:
    dotnet-version: 11.0.x
- name: Install and run dfconfig-encrypt
  if: inputs.encrypt_config
  env:
    NUGET_TOKEN: ${{ secrets.NUGET_TOKEN }}
    DFCOMMONLIB_ENCRYPTIONKEY: ${{ secrets.CONFIG_ENCRYPTIONKEY }}
  run: |
    dotnet nuget add source https://nuget.pkg.github.com/DarkFactorAS/index.json \
      --name DarkFactorAS --username DarkFactorAS --password "$NUGET_TOKEN" \
      --store-password-in-clear-text
    dotnet tool install --global DFCommonLib.ConfigEncryptor
    dfconfig-encrypt --file <config> --out <config>
```
