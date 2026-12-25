# syntax=docker/dockerfile:1

FROM mcr.microsoft.com/dotnet/sdk:11.0 AS build
WORKDIR /source

# Project files first, so that the restore layer is only rebuilt when they change.
# global.json makes the build fail if the SDK of the image is older than the one which the project requires.
COPY global.json Directory.Build.props ./
COPY src/Timekeeper.Core/Timekeeper.Core.csproj src/Timekeeper.Core/
COPY src/Timekeeper.UI/Timekeeper.UI.csproj src/Timekeeper.UI/
COPY src/Timekeeper.Web/Timekeeper.Web.csproj src/Timekeeper.Web/
COPY src/Timekeeper.Server/Timekeeper.Server.csproj src/Timekeeper.Server/
RUN dotnet restore src/Timekeeper.Server/Timekeeper.Server.csproj

COPY src/ src/
RUN dotnet publish src/Timekeeper.Server/Timekeeper.Server.csproj -c Release --no-restore -o /app

FROM mcr.microsoft.com/dotnet/aspnet:11.0
WORKDIR /app
COPY --from=build /app ./

# A new named volume takes over the ownership of this directory.
RUN mkdir /data && chown $APP_UID /data
VOLUME /data

ENV ASPNETCORE_HTTP_PORTS=8080 \
    Timekeeper__DatabasePath=/data/timekeeper.db
EXPOSE 8080
USER $APP_UID
ENTRYPOINT ["dotnet", "Timekeeper.Server.dll"]
