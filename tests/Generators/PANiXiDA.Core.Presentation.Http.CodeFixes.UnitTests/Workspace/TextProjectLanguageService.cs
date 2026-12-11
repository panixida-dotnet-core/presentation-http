using System.Composition;

using Microsoft.CodeAnalysis.Host;
using Microsoft.CodeAnalysis.Host.Mef;

namespace PANiXiDA.Core.Presentation.Http.CodeFixes.UnitTests.Workspace;

[ExportLanguageService(typeof(TextProjectLanguageService), LanguageName), Shared]
internal sealed class TextProjectLanguageService : ILanguageService
{
    internal const string LanguageName = "Http.Tests.Text";
}
