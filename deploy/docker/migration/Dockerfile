FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
WORKDIR /src
COPY . .
RUN dotnet restore src/Services/Database/Core.Database.Migrator/Core.Database.Migrator.csproj
RUN dotnet publish src/Services/Database/Core.Database.Migrator/Core.Database.Migrator.csproj \
    -c Release -o /app/publish --no-restore

FROM mcr.microsoft.com/dotnet/runtime:10.0 AS runtime
WORKDIR /app
RUN sed -i \
        -e 's|http://archive.ubuntu.com/ubuntu|https://azure.archive.ubuntu.com/ubuntu|g' \
        -e 's|http://security.ubuntu.com/ubuntu|https://azure.archive.ubuntu.com/ubuntu|g' \
        /etc/apt/sources.list.d/ubuntu.sources \
    && apt-get -o Acquire::Retries=3 -o APT::Update::Error-Mode=any update \
    && apt-get install -y --no-install-recommends libgssapi-krb5-2 \
    && rm -rf /var/lib/apt/lists/*
COPY --from=build /app/publish .
COPY deploy/migrations /app/migrations
COPY deploy/database /app/database
ENV MIGRATIONS_PATH=/app/migrations/versions
USER 10001:10001
ENTRYPOINT ["dotnet", "Core.Database.Migrator.dll"]
