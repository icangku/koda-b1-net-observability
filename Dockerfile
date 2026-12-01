# dotnet restore & build
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build

# directory
WORKDIR /src

# copy file .csproj each layer
COPY ["src/EfCore.Api/EfCore.csproj", "src/EfCore.Api/"]
COPY ["src/EfCore.Application/EfCore.Application.csproj", "src/EfCore.Application/"]
COPY ["src/EfCore.Domain/EfCore.Domain.csproj", "src/EfCore.Domain/"]
COPY ["src/EfCore.Infrastructure/EfCore.Infrastructure.csproj", "src/EfCore.Infrastructure/"]

# run
RUN dotnet restore "src/EfCore.Api/EfCore.csproj"

COPY src/ ./src/

# publish dotnet
RUN dotnet publish "src/EfCore.Api/EfCore.csproj" -c Release -o /app/publish/ --no-restore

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
ENTRYPOINT ["dotnet", "EfCore.dll"]