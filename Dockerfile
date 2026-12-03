FROM mcr.microsoft.com/dotnet/sdk:8.0 AS build
WORKDIR /src

COPY ["SwapIt.PL/SwapIt.PL.csproj", "SwapIt.PL/"]
COPY ["SwapIt.BLL/SwapIt.BLL.csproj", "SwapIt.BLL/"]
COPY ["SwapIt.DAL/SwapIt.DAL.csproj", "SwapIt.DAL/"]
RUN dotnet restore "SwapIt.PL/SwapIt.PL.csproj"

COPY . .
RUN dotnet publish "SwapIt.PL/SwapIt.PL.csproj" --configuration Release --output /app/publish --no-restore /p:UseAppHost=false

FROM mcr.microsoft.com/dotnet/aspnet:8.0 AS runtime
WORKDIR /app
ENV ASPNETCORE_URLS=http://0.0.0.0:8080
EXPOSE 8080
COPY --from=build /app/publish .
ENTRYPOINT ["dotnet", "SwapIt.PL.dll"]
