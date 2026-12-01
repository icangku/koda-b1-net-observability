# dotnet restore & build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

# directory
WORKDIR /src

# copy file .csproj each layer
COPY ["EfCore.Api/EfCore.Api.csproj", "EfCore.Api/"]
COPY ["EfCore.Application/EfCore.Application.csproj", "EfCore.Application/"]
COPY ["EfCore.Infrastructure/EfCore.Infrastructure.csproj", "EfCore.Infrastructure/"]
COPY ["EfCore.Domain/EfCore.Domain.csproj", "EfCore.Domain/"]

# run
RUN dotnet restore "src/EfCore.Mvc/EfCore.Mvc.csproj"

COPY src/ ./src/

# publish dotnet
RUN dotnet publish "src/EfCore.Api/EfCore.Api.csproj" -c Release -o /app/publish/ --no-restore
Release -o /app/publish --no-restore

# 2. Runtime App
FROM mcr.microsoft.com/dotnet/aspnet:10.0 AS runtime
WORKDIR /app
COPY --from=build /app/publish .

# Menentukan port yg digunakan ASP.NET CORE
ENV ASPNETCORE_HTTP_PORTS=9099
EXPOSE 9099

# Menjalankan aplikasi sebagai non-root user
USER $APP_UID
# Container akan menentukan dan menjalankan
ENTRYPOINT ["dotnet", "EfCore.Api.dll"]