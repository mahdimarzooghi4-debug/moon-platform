FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src

COPY . .
RUN dotnet restore Moon.Platform.slnx
RUN dotnet publish src/Moon.Platform.Api/Moon.Platform.Api.csproj \
    -c Release \
    --no-restore \
    -o /app/publish \
    /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

ENV ASPNETCORE_URLS=http://+:8080
EXPOSE 8080
RUN install -d -o app -g app -m 0700 /var/lib/moon/reports \
    && install -o app -g app -m 0600 /dev/null /var/lib/moon/reports/.volume-initialized
USER app

ENTRYPOINT ["dotnet", "Moon.Platform.Api.dll"]
