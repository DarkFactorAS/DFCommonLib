# Use .NET 11 image
FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build-env
WORKDIR /app

# Copy files
COPY ./ ./

# Restore and build web
RUN dotnet restore DFCommonLib.TestAppServer/DFCommonLib.TestAppServer.csproj
RUN dotnet publish DFCommonLib.TestAppServer/DFCommonLib.TestAppServer.csproj -c Release -o out

# Create self signed sertificate
RUN dotnet dev-certs https -ep /app/out/certificate.pfx -p smurfepoliz
RUN dotnet dev-certs https --trust

# Build runtime image
FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build-env /app/out .
ENTRYPOINT ["dotnet", "DFCommonLib.TestAppServer.dll"]

EXPOSE 6100:80
