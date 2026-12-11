# Research: Roslyn analyzers that match calls into a third-party static class

Tags: [V] fetched this session; [M] from memory, unverified.

## 1. How do we find calls to specific methods of a static class so every spelling matches?

**Findings**

- `using static` imports the static members and nested types of one type. Inherited members are not imported. `using A = X;` is file-scoped, and `global` makes any using apply to the whole compilation. These are lookup rules in the compiler. An analyzer that works on bound symbols never sees them. [V] https://learn.microsoft.com/en-us/dotnet/csharp/language-reference/keywords/using-directive
- An `IInvocationOperation` is the bound call. It carries the resolved `TargetMethod`, so the spelling (alias, static import, qualified name, call through a derived nested type) is already gone. A syntax-node action sees only text such as `BulletText(...)` and would have to call the semantic model to get the same answer. [M] Operation kinds are listed at https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.operationkind
- Roslyn's own BannedApiAnalyzers register `RegisterOperationAction` for `Invocation`, `ObjectCreation`, `MethodReference`, `PropertyReference`, `FieldReference`, `Conversion` and more. They add `RegisterSyntaxNodeAction` only for cref and base-type lists, which have no operations. [V] https://raw.githubusercontent.com/dotnet/roslyn/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.BannedApiAnalyzers/Core/SymbolIsBannedAnalyzerBase.cs
- That analyzer resolves each banned documentation-comment ID to symbols once, with `DocumentationCommentId.GetSymbolsForDeclarationId(id, compilation)`. At each call site it does a cheap name-keyed dictionary lookup, then compares with `SymbolEqualityComparer.Default`. It does not compute an ID per call. [V] same file as above.
- It starts from `symbol.OriginalDefinition`, so constructed generics match their open definition. For members it walks only the override chain, not the base-type hierarchy. A member symbol already names its declaring type, so a call through `Outer.Inner` to an inherited static reports `Outer` as the containing type. [V] same file. The last sentence about the containing type is my reading of the behaviour. [M]
- `Compilation.GetTypeByMetadataName` returns null when the type is missing or ambiguous. Ambiguity arises when two referenced assemblies define the same metadata name. `GetTypesByMetadataName` exists for finer control. [V] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.compilation.gettypebymetadataname
- `RegisterCompilationStartAction` runs once per compilation. This is the place to resolve target types and build the set of banned methods, then register the per-call action only if the type resolved. [M] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostics.analysiscontext.registercompilationstartaction

**Applied to us.** Use `RegisterOperationAction` on `OperationKind.Invocation`. In compilation start, resolve `Brutal.ImGuiApi.ImGui` once and bail out (register nothing) if it is null. For each call, take `TargetMethod.OriginalDefinition` and require `ContainingType` to equal `ImGui` or `ImGui+Internal` by `SymbolEqualityComparer.Default`. Then match the method name and the format parameter's name against a table built once. This covers `using static`, aliases, `global using`, full names and `Outer.Inner : Outer` calls, because all of them bind to the same method symbol. A user type with the same name is a different symbol and never matches. Do not match by name alone.

## 2. How do we tell a compile-time literal through implicit conversions and interpolated handlers?

**Findings**

- `IOperation.ConstantValue` is an `Optional<object>`. `HasValue` is true when the expression is a compile-time constant. Constant strings, `const` fields and `"a" + "b"` all report a value. [V] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.operations.iconversionoperation (inherited member table)
- `IConversionOperation` has `Operand`, `OperatorMethod` (null unless a user-defined operator is used), `IsImplicit` (inherited, true when the compiler inserted it) and `Conversion`. [V] same page.
- Roslyn does not fold a call to a user-defined conversion operator into a constant. So for `string -> ImString` through an implicit operator, `Value.ConstantValue` is empty and you must unwrap: if the argument value is an implicit `IConversionOperation` with a non-null `OperatorMethod`, test `Operand.ConstantValue` instead. [M] The unwrapping rule is my inference from the properties above, not a documented rule. Cover it with a test.
- `IUtf8StringOperation` is a `u8` literal with a `Value` (the string). Treat it as a literal. [V] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.operations.iutf8stringoperation
- `IInterpolatedStringHandlerCreationOperation` is an interpolated string converted to a handler type. `Content` is an `IInterpolatedStringOperation` (or an addition of them). `HandlerCreation` is the handler construction. An interpolated string with no holes still has this shape, and `Content.ConstantValue` may be set for all-literal content. [V] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.operations.iinterpolatedstringhandlercreationoperation. The remark about all-literal content is [M].
- `IArgumentOperation.Value` is the argument after conversion to the parameter type. [M, confirmed by the CE0005 tests]
- CA2241 is a format-string analyzer. Its user documentation says it checks `string format` plus object arguments for a configurable method list, matched by name or by documentation ID. It says nothing on non-constant formats. [V] https://learn.microsoft.com/en-us/dotnet/fundamentals/code-analysis/quality-rules/ca2241. I could not fetch its source this session. My recollection is that it returns early when the format has no constant value, so it stays silent, not noisy. [M]

**Applied to us.** Decide "literal" with one helper: strip conversions, then accept a `ConstantValue` string or an `IUtf8StringOperation`. Everything else, interpolated strings included, is non-literal. The CE0005 tests prove the unwrapping for `string`, `u8` and `const` arguments. CA2241 stays silent on non-constants; our rule exists to flag them. A literal with a lone `%` is flagged too: these calls pass no arguments, so a conversion reads memory it was never given.

## 3. How do we cheaply decide that code is inside a screen?

**Findings**

- A symbol start action runs exactly once per symbol of the registered kind, before other actions on that symbol or its members. It can register operation and syntax actions scoped to that symbol and its members, and a symbol end action. [V] https://raw.githubusercontent.com/dotnet/roslyn/main/docs/analyzers/Analyzer%20Actions%20Semantics.md
- "Members" of a type come from `GetMembers`, which includes nested types. The page does not say whether scoped operation actions reach nested types. [V, partial] same page. Measured with the CE0008 tests: they do not. A nested type gets its own symbol start and its own actions.
- Cost of each test: `INamedTypeSymbol.AllInterfaces` and the `BaseType` chain are metadata-backed walks. `GetAttributes()` materialises attribute data. `ContainingNamespace` is a cheap property. None are free per call, so compute once per type. [M] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.inamedtypesymbol.allinterfaces
- Lambdas and local functions are not types. Their `ISymbol.ContainingSymbol` chain leads to the enclosing method, then to the type. A per-type decision therefore covers them for free when the operation action is registered inside the type's symbol start. Nested types need their own decision, or an upward walk through `ContainingType`. [M] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.isymbol.containingsymbol

**Applied to us.** The engine's answer fits: a screen is a type for which `IsScreen` is true, meaning it implements `CaelithasEngine.UI.IScreen` directly or through a base. Evaluate it in `RegisterSymbolStartAction` for `SymbolKind.NamedType`. If the type is a screen, register the CE0008 operation action inside that start action. The action then runs only for that type's members, and nothing else pays. Nothing in the sources argues against this.

Fail-open or fail-closed:

- An opt-in attribute fails open: a forgotten attribute silently disables CE0008 for that screen.
- An interface the navigation stack requires fails closed: a type that is not an `IScreen` cannot be pushed, so it cannot escape the rule.

Choose the interface. Decide for nested types explicitly: we walk `ContainingType`, so a type nested in a screen is part of it, and the rule page says so. Resolve `IScreen` once in compilation start. If it is null (the project does not reference the UI package), register nothing.

## 4. Best-practice settings and delivery

**Findings**

- Call `EnableConcurrentExecution()` in `Initialize`. The analyzer must then be safe to run in parallel. By default no actions of one analyzer run concurrently. End actions never overlap non-end actions on the same unit. [V] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostics.analysiscontext.enableconcurrentexecution and the Analyzer Actions Semantics page above.
- Call `ConfigureGeneratedCodeAnalysis`. Docs say the default is "an appropriate default mode" and that analyzers are recommended to call it with the flags they need. The common choice is `GeneratedCodeAnalysisFlags.None`. [V] https://learn.microsoft.com/en-us/dotnet/api/microsoft.codeanalysis.diagnostics.analysiscontext.configuregeneratedcodeanalysis
- `Initialize` can run several times per analyzer instance but only once per compilation. Per-compilation state belongs in compilation start, not in analyzer fields. [V] Analyzer Actions Semantics page.
- Release tracking: `AnalyzerReleases.Shipped.md` and `AnalyzerReleases.Unshipped.md` are Markdown files with `## Release X.Y` headings and tables under `### New Rules`, `### Removed Rules`, `### Changed Rules`. Shipped is frozen. Unshipped starts empty each release. Roslyn's rules RS2000 to RS2008 (as of main) enforce that rules appear in these files. [V] https://raw.githubusercontent.com/dotnet/roslyn/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/ReleaseTrackingAnalyzers.Help.md and https://raw.githubusercontent.com/dotnet/roslyn/main/src/RoslynAnalyzers/Microsoft.CodeAnalysis.Analyzers/Core/AnalyzerReleases.Shipped.md
- Analyzers ship in a NuGet package under `analyzers/dotnet/cs/*.dll`. The `dotnet` segment is the only valid framework value, and `cs` loads the DLL only for C# projects. Extra files must come through `.props` or `.targets`. [V] https://learn.microsoft.com/en-us/nuget/guides/analyzers-conventions
- Transitive flow: the default `PrivateAssets` is `contentfiles;analyzers;build`. Those assets are used by the project that references the package but do not flow to its parent, so a package that depends on Core does not pass Core's analyzers on. `buildTransitive` `.props` and `.targets` do flow to every consuming project. [V] https://learn.microsoft.com/en-us/nuget/consume-packages/package-references-in-project-files

**Applied to us.** Call `EnableConcurrentExecution()` and `ConfigureGeneratedCodeAnalysis(None)`. Keep all state in an immutable object built in compilation start, with no per-call allocation (the engine's hot-path rule). List CE0005 and CE0008 in `AnalyzerReleases.Unshipped.md`. Under `analyzers/dotnet/cs`, Core's analyzers would reach only projects that reference Core directly, and not a game that references `CaelithasEngine` or `CaelithasEngine.UI`. So Core packs the DLL in `buildTransitive/analyzers`, and its `buildTransitive` targets add it as an `Analyzer` item. Checked with packed packages: a direct consumer of Core and a consumer of a package that depends on Core each got `CE0002` exactly once.

## Gaps

CA2241 source and `IArgumentOperation` were not fetched.
