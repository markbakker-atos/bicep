// Copyright (c) Microsoft Corporation.
// Licensed under the MIT License.

using System.IO.Abstractions;
using Bicep.Cli.Arguments;
using Bicep.Cli.Helpers;
using Bicep.Core.Configuration;
using Bicep.Core.Diagnostics;
using Bicep.Core.Extensions;
using Bicep.Core.Features;
using Bicep.Core.FileSystem;
using Bicep.Core.Parsing;
using Bicep.Core.PrettyPrint;
using Bicep.Core.PrettyPrintV2;
using Bicep.Core.SourceGraph;
using Bicep.Core.Text;
using Bicep.Core.Utils;
using Bicep.IO.Abstraction;
using System.Text;

namespace Bicep.Cli.Commands;

public class FormatCommand(
    IOContext io,
    IFileExplorer fileExplorer,
    ISourceFileFactory sourceFileFactory,
    InputOutputArgumentsResolver inputOutputArgumentsResolver) : ICommand
{
    public int Run(FormatArguments args)
    {
        var anyDifferences = false;

        foreach (var (inputUri, outputUri) in inputOutputArgumentsResolver.ResolveFilePatternInputOutputArguments(args))
        {
            ArgumentHelper.ValidateBicepOrBicepParamFile(inputUri);

            var differs = this.Format(args, inputUri, outputUri, args.OutputToStdOut);
            anyDifferences |= differs;
        }

        if (args.CheckOnly && anyDifferences)
        {
            // Non-zero exit code indicates that at least one file is not correctly formatted.
            return 2;
        }

        return 0;
    }

    // Returns true if the formatted output differs from the original.
    public bool Format(FormatArguments args, IOUri inputUri, IOUri outputUri, bool outputToStdOut)
    {
        if (!fileExplorer.GetFile(inputUri).TryReadAllText().IsSuccess(out var fileContents, out var diagnosticBuilder))
        {
            var diagnostic = diagnosticBuilder(DiagnosticBuilder.ForPosition(TextSpan.TextDocumentStart));
            throw new DiagnosticException(diagnostic);
        }

        if (sourceFileFactory.CreateSourceFile(inputUri, fileContents) is not BicepSourceFile sourceFile)
        {
            throw new InvalidOperationException("Unable to create Bicep source file.");
        }

        string formatted;

        if (sourceFile.Features.LegacyFormatterEnabled)
        {
            var v2Options = GetPrettyPrinterOptions(sourceFile, args);
            var legacyOptions = PrettyPrintOptions.FromV2Options(v2Options);
            formatted = PrettyPrinter.PrintProgram(sourceFile.ProgramSyntax, legacyOptions, sourceFile.LexingErrorLookup, sourceFile.ParsingErrorLookup);
        }
        else
        {
            var options = GetPrettyPrinterOptions(sourceFile, args);
            var context = PrettyPrinterV2Context.Create(options, sourceFile.LexingErrorLookup, sourceFile.ParsingErrorLookup);

            using var sw = new StringWriter();
            PrettyPrinterV2.PrintTo(sw, sourceFile.ProgramSyntax, context);
            formatted = sw.ToString();
        }

        var differs = !string.Equals(fileContents, formatted, StringComparison.Ordinal);

        if (args.CheckOnly)
        {
            if (differs)
            {
                io.Output.WriteLine($"File not formatted: {inputUri.GetFilePath()}");
                //io.Output.Write(GenerateUnifiedDiff(fileContents, formatted, inputUri.GetFilePath()));
                io.Output.Flush();
            }
            // Do not modify files in check mode.
            return differs;
        }

        // Normal (write) behavior:
        if (outputToStdOut)
        {
            io.Output.Write(formatted);
            io.Output.Flush();
        }
        else
        {
            // Only write if actually changed to avoid touching timestamps unnecessarily.
            if (differs)
            {
                fileExplorer.GetFile(outputUri).WriteAllText(formatted);
            }
        }

        return differs;
    }

    private static PrettyPrinterV2Options GetPrettyPrinterOptions(BicepSourceFile sourceFile, FormatArguments args)
    {
        var options = sourceFile.Configuration.Formatting.Data;

        if (args.NewlineKind is not null)
        {
            options = options with { NewlineKind = args.NewlineKind.Value };
        }

        if (args.IndentKind is not null)
        {
            options = options with { IndentKind = args.IndentKind.Value };
        }

        if (args.IndentSize is not null)
        {
            options = options with { IndentSize = args.IndentSize.Value };
        }

        if (args.InsertFinalNewline is not null)
        {
            options = options with { InsertFinalNewline = args.InsertFinalNewline.Value };
        }

        return options;
    }


}
