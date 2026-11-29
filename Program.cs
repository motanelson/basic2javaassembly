
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;

class Program
{
    static int Main(string[] args)
    {
        Console.BackgroundColor = ConsoleColor.White;
        Console.ForegroundColor = ConsoleColor.Black;
        Console.Clear();
        // Require exactly two arguments.
        if (args.Length != 2)
        {
            Console.WriteLine("BASIC to JVM Assembly Compiler");
            Console.WriteLine("Usage: BasicToJVM input.bas output.j");
            return 1;
        }

        try
        {
            string source = File.ReadAllText(args[0]);
            Compiler compiler = new Compiler(source);
            string output = compiler.Compile();

            File.WriteAllText(args[1], output, new UTF8Encoding(false));

            Console.WriteLine("Compilation successful.");
            Console.WriteLine("Input : " + args[0]);
            Console.WriteLine("Output: " + args[1]);
            return 0;
        }
        catch (Exception ex)
        {
            Console.WriteLine("Compiler error: " + ex.Message);
            return 1;
        }
    }
}

class Compiler
{
    private string source;
    private List<string> output = new List<string>();
    private Dictionary<string, int> variables =
        new Dictionary<string, int>();

    private int nextSlot = 1;
    private int stackLimit = 64;

    public Compiler(string source)
    {
        this.source = source;
    }

    private int GetSlot(string name)
    {
        name = name.ToUpperInvariant();

        if (!variables.ContainsKey(name))
            variables[name] = nextSlot++;

        return variables[name];
    }

    private void Emit(string instruction)
    {
        output.Add("    " + instruction);
    }

    private void EmitLabel(string label)
    {
        output.Add(label + ":");
    }

    private string EscapeJavaString(string text)
    {
        StringBuilder result = new StringBuilder();

        foreach (char c in text)
        {
            switch (c)
            {
                case '\\':
                    result.Append("\\\\");
                    break;
                case '"':
                    result.Append("\\\"");
                    break;
                case '\n':
                    result.Append("\\n");
                    break;
                case '\r':
                    result.Append("\\r");
                    break;
                case '\t':
                    result.Append("\\t");
                    break;
                default:
                    result.Append(c);
                    break;
            }
        }

        return result.ToString();
    }

    private void EmitPrintString(string text)
    {
        if (text.Length == 0)
            return;

        Emit("getstatic java/lang/System/out Ljava/io/PrintStream;");
        Emit("ldc \"" + EscapeJavaString(text) + "\"");
        Emit("invokevirtual java/io/PrintStream/print(Ljava/lang/String;)V");
    }

    private void EmitPrintInteger(string expression, string lineRef)
    {
        CompileExpression(expression, lineRef);

        Emit("invokestatic java/lang/String/valueOf(I)Ljava/lang/String;");
        Emit("getstatic java/lang/System/out Ljava/io/PrintStream;");
        Emit("swap");
        Emit("invokevirtual java/io/PrintStream/print(Ljava/lang/String;)V");
    }

    public string Compile()
    {
        output.Clear();
        variables.Clear();
        nextSlot = 1;

        string[] lines = source.Replace("\r", "").Split('\n');

        // Parse BASIC lines.
        List<BasicLine> parsed = new List<BasicLine>();

        for (int i = 0; i < lines.Length; i++)
        {
            string raw = lines[i].Trim();

            if (raw.Length == 0)
                continue;

            Match m = Regex.Match(raw, @"^(\d+)\s*(.*)$");

            string lineNumber = null;
            string statement = raw;

            if (m.Success)
            {
                lineNumber = m.Groups[1].Value;
                statement = m.Groups[2].Value.Trim();
            }

            if (statement.Length == 0)
                continue;

            // Reject unsupported commands.
            string upper = statement.ToUpperInvariant();

            string[] forbidden =
            {
                "GOSUB", "RETURN", "SUB", "FUNCTION",
                "CALL", "SIN", "COS", "TAN",
                "ASIN", "ACOS", "ATAN", "DRAW",
                "CIRCLE", "PLOT", "SCREEN", "COLOR",
                "GRAPHICS", "PSET", "LINE"
            };

            foreach (string word in forbidden)
            {
                if (Regex.IsMatch(upper, @"\b" + word + @"\b"))
                {
                    throw new Exception(
                        "Line " + (lineNumber ?? (i + 1).ToString()) +
                        ": Unsupported command: " + word);
                }
            }

            parsed.Add(new BasicLine
            {
                Number = lineNumber,
                Statement = statement,
                SourceIndex = i + 1
            });
        }

        // JVM assembly header.
        output.Add(".class public GeneratedBasicProgram");
        output.Add(".super java/lang/Object");
        output.Add("");
        output.Add(".method public static main([Ljava/lang/String;)V");
        output.Add("    .limit stack " + stackLimit);
        output.Add("    .limit locals 128");
        output.Add("");

        // Generate code.
        foreach (BasicLine line in parsed)
        {
            if (line.Number != null)
                EmitLabel("L_" + line.Number);

            CompileStatement(line.Statement,
                line.Number ?? line.SourceIndex.ToString());
        }

        // Terminate program.
        EmitLabel("L_SYS_EXIT");
        Emit("return");

        output.Add(".end method");

        return string.Join("\n", output);
    }

    private void CompileStatement(string stmt, string lineRef)
    {
        // REM comments.
        if (Regex.IsMatch(stmt, @"^REM\b", RegexOptions.IgnoreCase))
        {
            Emit("nop");
            return;
        }

        // LET assignment.
        Match assignment = Regex.Match(
            stmt,
            @"^(?:LET\s+)?([A-Za-z][A-Za-z0-9]*)\s*=\s*(.+)$",
            RegexOptions.IgnoreCase);

        if (assignment.Success)
        {
            string variable = assignment.Groups[1].Value;
            string expression = assignment.Groups[2].Value;

            CompileExpression(expression, lineRef);
            Emit("istore " + GetSlot(variable));
            return;
        }

        // GOTO.
        Match go = Regex.Match(stmt, @"^GOTO\s+(\d+)$",
            RegexOptions.IgnoreCase);

        if (go.Success)
        {
            Emit("goto L_" + go.Groups[1].Value);
            return;
        }

        // IF condition THEN line.
        Match condition = Regex.Match(
            stmt,
            @"^IF\s+(.+?)\s*(<=|>=|<>|<|>|=)\s*(.+?)\s+THEN\s+(\d+)$",
            RegexOptions.IgnoreCase);

        if (condition.Success)
        {
            string left = condition.Groups[1].Value;
            string op = condition.Groups[2].Value;
            string right = condition.Groups[3].Value;
            string target = condition.Groups[4].Value;

            CompileExpression(left, lineRef);
            CompileExpression(right, lineRef);

            string branch = "";

            switch (op)
            {
                case "=": branch = "if_icmpeq"; break;
                case "<>": branch = "if_icmpne"; break;
                case "<": branch = "if_icmplt"; break;
                case "<=": branch = "if_icmple"; break;
                case ">": branch = "if_icmpgt"; break;
                case ">=": branch = "if_icmpge"; break;
            }

            Emit(branch + " L_" + target);
            return;
        }

        // PRINTF.
        Match print = Regex.Match(stmt, @"^PRINTF\s+(.+)$",
            RegexOptions.IgnoreCase);

        if (print.Success)
        {
            CompilePrintf(print.Groups[1].Value.Trim(), lineRef);
            return;
        }

        // END.
        if (Regex.IsMatch(stmt, @"^END$", RegexOptions.IgnoreCase))
        {
            Emit("goto L_SYS_EXIT");
            return;
        }

        throw new Exception(
            "Line " + lineRef + ": Unknown BASIC statement: " + stmt);
    }

    private List<string> SplitArguments(string text)
    {
        List<string> result = new List<string>();

        StringBuilder current = new StringBuilder();
        bool insideString = false;
        int depth = 0;

        for (int i = 0; i < text.Length; i++)
        {
            char c = text[i];

            if (c == '"' && (i == 0 || text[i - 1] != '\\'))
                insideString = !insideString;

            if (!insideString)
            {
                if (c == '(') depth++;
                if (c == ')') depth--;

                if (c == ',' && depth == 0)
                {
                    result.Add(current.ToString().Trim());
                    current.Clear();
                    continue;
                }
            }

            current.Append(c);
        }

        if (current.Length > 0)
            result.Add(current.ToString().Trim());

        return result;
    }

    private void CompilePrintf(string text, string lineRef)
    {
        if (!text.StartsWith("\""))
        {
            // Print a single integer expression.
            EmitPrintInteger(text, lineRef);
            return;
        }

        // Extract the format string.
        int quoteEnd = -1;
        bool escaped = false;

        for (int i = 1; i < text.Length; i++)
        {
            if (text[i] == '\\' && !escaped)
            {
                escaped = true;
                continue;
            }

            if (text[i] == '"' && !escaped)
            {
                quoteEnd = i;
                break;
            }

            escaped = false;
        }

        if (quoteEnd < 0)
            throw new Exception("Line " + lineRef + ": Missing quote.");

        string format = text.Substring(1, quoteEnd - 1);

        string remaining = text.Substring(quoteEnd + 1).Trim();

        List<string> args = new List<string>();

        if (remaining.StartsWith(","))
        {
            args = SplitArguments(remaining.Substring(1));
        }
        else if (remaining.Length > 0)
        {
            throw new Exception("Line " + lineRef + ": Invalid PRINTF.");
        }

        int argIndex = 0;
        StringBuilder literal = new StringBuilder();

        for (int i = 0; i < format.Length; i++)
        {
            char c = format[i];

            if (c == '\\' && i + 1 < format.Length)
            {
                char next = format[++i];

                switch (next)
                {
                    case 'n': literal.Append('\n'); break;
                    case 'r': literal.Append('\r'); break;
                    case 't': literal.Append('\t'); break;
                    case '\\': literal.Append('\\'); break;
                    case '"': literal.Append('"'); break;
                    default: literal.Append(next); break;
                }

                continue;
            }

            if (c == '%' && i + 1 < format.Length)
            {
                char next = format[i + 1];

                // Literal percent sign.
                if (next == '%')
                {
                    literal.Append('%');
                    i++;
                    continue;
                }

                // Integer placeholder.
                if (next == 'd')
                {
                    EmitPrintString(literal.ToString());
                    literal.Clear();
                    i++;

                    if (argIndex >= args.Count)
                    {
                        throw new Exception(
                            "Line " + lineRef + ": Missing PRINTF argument.");
                    }

                    EmitPrintInteger(args[argIndex++], lineRef);
                    continue;
                }
            }

            literal.Append(c);
        }

        EmitPrintString(literal.ToString());

        if (argIndex != args.Count)
        {
            throw new Exception(
                "Line " + lineRef + ": Too many PRINTF arguments.");
        }
    }

    private void CompileExpression(string expression, string lineRef)
    {
        ExpressionParser parser = new ExpressionParser(
            expression,
            this,
            lineRef);

        parser.Parse();
    }

    public void EmitExpressionInstruction(string instruction)
    {
        Emit(instruction);
    }

    public int ExpressionSlot(string name)
    {
        return GetSlot(name);
    }
}

class BasicLine
{
    public string Number;
    public string Statement;
    public int SourceIndex;
}

class ExpressionParser
{
    private List<string> tokens = new List<string>();
    private int position = 0;
    private Compiler compiler;
    private string lineRef;

    public ExpressionParser(string expression, Compiler compiler, string lineRef)
    {
        this.compiler = compiler;
        this.lineRef = lineRef;

        // Tokenize arithmetic expressions.
        MatchCollection matches = Regex.Matches(
            expression,
            @"[A-Za-z][A-Za-z0-9]*|\d+|[+\-*/()]");

        foreach (Match m in matches)
            tokens.Add(m.Value);

        string rebuilt = string.Concat(tokens);

        string cleaned = Regex.Replace(expression, @"\s+", "");

        if (rebuilt != cleaned)
        {
            throw new Exception(
                "Line " + lineRef + ": Invalid expression: " + expression);
        }
    }

    public void Parse()
    {
        ParseAddSub();

        if (position != tokens.Count)
        {
            throw new Exception(
                "Line " + lineRef + ": Unexpected token " +
                tokens[position]);
        }
    }

    private void ParseAddSub()
    {
        ParseMulDiv();

        while (position < tokens.Count)
        {
            string op = tokens[position];

            if (op != "+" && op != "-")
                break;

            position++;
            ParseMulDiv();

            compiler.EmitExpressionInstruction(
                op == "+" ? "iadd" : "isub");
        }
    }

    private void ParseMulDiv()
    {
        ParseUnary();

        while (position < tokens.Count)
        {
            string op = tokens[position];

            if (op != "*" && op != "/")
                break;

            position++;
            ParseUnary();

            compiler.EmitExpressionInstruction(
                op == "*" ? "imul" : "idiv");
        }
    }

    private void ParseUnary()
    {
        if (position < tokens.Count && tokens[position] == "-")
        {
            position++;
            ParseUnary();
            compiler.EmitExpressionInstruction("ineg");
            return;
        }

        ParsePrimary();
    }

    private void ParsePrimary()
    {
        if (position >= tokens.Count)
            throw new Exception("Line " + lineRef + ": Unexpected expression.");

        string token = tokens[position++];

        // Parenthesized expression.
        if (token == "(")
        {
            ParseAddSub();

            if (position >= tokens.Count || tokens[position] != ")")
                throw new Exception("Line " + lineRef + ": Missing ')'.");

            position++;
            return;
        }

        // Integer constant.
        if (Regex.IsMatch(token, @"^\d+$"))
        {
            int value = int.Parse(token);

            if (value >= -128 && value <= 127)
                compiler.EmitExpressionInstruction("bipush " + value);
            else if (value >= -32768 && value <= 32767)
                compiler.EmitExpressionInstruction("sipush " + value);
            else
                compiler.EmitExpressionInstruction("ldc " + value);

            return;
        }

        // Variable.
        if (Regex.IsMatch(token, @"^[A-Za-z][A-Za-z0-9]*$"))
        {
            compiler.EmitExpressionInstruction(
                "iload " + compiler.ExpressionSlot(token));

            return;
        }

        throw new Exception(
            "Line " + lineRef + ": Invalid token " + token);
    }
}
