DFCommonLib is a generic utility library used in other projects

Version Change:
* 1.11.0 : Upgraded dependencies to latest stable versions (JwtBearer 10.0.16/11.0.1, Microsoft.NET.Test.Sdk 18.13.0) and pinned Microsoft.Bcl.Cryptography to a patched version to resolve the NU1903 vulnerability build error.
* 1.10.1 : Version bump for new package deployment.
* 1.10.0 : Updated all PackageReferences to latest stable versions (JwtBearer and Swashbuckle selected per target framework; NUnit 5, Moq 4.21, MySql.Data 26.10.0).
* 1.9.0 : Multi-targeted DFCommonLib for net9.0, net10.0 and net11.0; moved unit tests, TestApp client/server and ConfigEncryptor/ConfigDecryptor tools to net11.0; CI, Docker and VS Code configs now use the .NET 11 SDK.
* 1.7.2 : Refactored encryption to explicit key input across DFCrypt/config, added AppName-scoped env key resolution (<AppName>_EncryptionKey), enhanced ConfigEncryptor file mode (--file, optional --out, encrypted- prefixed output, IsConfigEncrypted=true, output written to file only when --out is specified), updated related tests/encrypted config, and bumped DFCommonLib plus TestApp client/server versions to 1.7.2.
* 1.7.0 : Updated DFCrypt encryption to AES-GCM (authenticated encryption), replaced prior AES-CBC flow, and added explicit encryption key configuration via DFCommonLib_EncryptionKey
* 1.5.9 : Framework for OAuth2 client and server