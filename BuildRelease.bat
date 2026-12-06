@echo off

cd ./src/BedrockBoot

dotnet publish -c Release -f net10.0-windows10.0.19041.0 -r win-x64 /p:PublishSingleFile=true /p:IncludeNativeLibrariesForSelfExtract=true -o "./../../release/" /p:BuildType=Release