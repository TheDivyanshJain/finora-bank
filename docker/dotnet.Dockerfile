# Builds one ASP.NET Core service. Run from the repository root:
#   docker build -f docker/dotnet.Dockerfile --build-arg PROJECT=FinoraBank.Auth.Api .
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
ARG PROJECT
WORKDIR /src
COPY Directory.Build.props ./
COPY src/ src/
RUN dotnet publish "src/$PROJECT/$PROJECT.csproj" -c Release -o /app /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:11.0
ARG PROJECT
WORKDIR /app
COPY --from=build /app .
ENV APP_DLL="$PROJECT.dll"
# The base image listens on 8080 and provides the unprivileged "app" user.
USER $APP_UID
EXPOSE 8080
ENTRYPOINT ["sh", "-c", "exec dotnet \"$APP_DLL\" \"$@\"", "--"]
