FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ src/
RUN dotnet publish src/FinoraBank.Ledger.Functions/FinoraBank.Ledger.Functions.csproj -c Release -o /home/site/wwwroot

FROM mcr.microsoft.com/azure-functions/dotnet-isolated:4-dotnet-isolated10.0
# Security fixes released after the base image was built, whichever package manager the image has.
RUN if command -v apt-get >/dev/null; then apt-get update && apt-get upgrade -y && rm -rf /var/lib/apt/lists/*; \
    elif command -v tdnf >/dev/null; then tdnf upgrade -y && tdnf clean all; fi
ENV AzureWebJobsScriptRoot=/home/site/wwwroot AzureFunctionsJobHost__Logging__Console__IsEnabled=true
COPY --from=build /home/site/wwwroot /home/site/wwwroot
