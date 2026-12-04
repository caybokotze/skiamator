@echo off
rem Runs the Skiamator CLI from source. Usage: skiamator render videos\hello.yaml
dotnet run --project "%~dp0src\Skiamator.Cli" -c Release -- %*
