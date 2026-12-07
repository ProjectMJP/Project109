using System;
using System.Collections.Immutable;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;

namespace EventBinderGenerator
{
    /// <summary>
    /// Project109 컴파일 타임 아키텍처·성능 규칙 Roslyn DiagnosticAnalyzer입니다.
    /// - P109001: UnityEngine.Object 파생 타입의 Fake Null 연산자(?. / ?[] / ?? / ??=) 사용 차단
    /// - P109002: 클로저 할당을 유발하는 EventBus&lt;T&gt;.Invoke 호출 차단 (정적 Dispatcher 사용 강제)
    /// - P109003: 폴더 계층 기반 금지 역참조(Core/Data/World/Input 계층 경계 위반) 컴파일 타임 차단
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class Project109ArchitectureAnalyzer : DiagnosticAnalyzer
    {
        public const string FakeNullDiagnosticId = "P109001";
        public const string EventBusInvokeDiagnosticId = "P109002";
        public const string LayerDependencyDiagnosticId = "P109003";

        private enum ArchitectureLayer
        {
            Unknown = 0,
            Core,
            Data,
            WorldCombat,
            World,
            Managers,
            UI,
            Input,
            Lua
        }

        private static readonly DiagnosticDescriptor FakeNullRule = new DiagnosticDescriptor(
            id: FakeNullDiagnosticId,
            title: "UnityEngine.Object Fake Null 연산자 사용 금지",
            messageFormat: "UnityEngine.Object 파생 타입 '{0}'에 '{1}' 연산자를 사용할 수 없습니다. 명시적인 '== null' 또는 '!= null' 검사를 사용하세요.",
            category: "Project109.Architecture",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "UnityEngine.Object 파생 객체는 파괴 후에도 C# 참조가 null이 아닐 수 있어 '?.'/'?[]'/'??'/'??=' 연산자가 수명 검사를 우회합니다.");

        private static readonly DiagnosticDescriptor EventBusInvokeRule = new DiagnosticDescriptor(
            id: EventBusInvokeDiagnosticId,
            title: "EventBus.Invoke 직접 호출 금지",
            messageFormat: "'{0}' 호출은 클로저 힙 할당을 유발합니다. Roslyn SG가 생성한 정적 Dispatcher(CombatEventDispatcher / PlayerEventDispatcher)를 사용하세요.",
            category: "Project109.Performance",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "핫패스 GC 방지를 위해 EventBus<T>.Invoke 대신 무할당 정적 Dispatcher 메서드를 사용해야 합니다.");

        private static readonly DiagnosticDescriptor LayerDependencyRule = new DiagnosticDescriptor(
            id: LayerDependencyDiagnosticId,
            title: "계층 경계 역참조 금지",
            messageFormat: "'{0}' 계층에서 '{1}' 계층의 타입 '{2}'을(를) 직접 참조할 수 없습니다. PROJECT_MAP.md §3 계층 의존 규칙을 준수하세요.",
            category: "Project109.Architecture",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "Core(L0) → Data(L1) → World(L2) → Managers(L3) / UI(L4) / Input(L5) 계층 경계 역참조를 컴파일 타임에 차단합니다.");

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(FakeNullRule, EventBusInvokeRule, LayerDependencyRule);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();

            context.RegisterCompilationStartAction(compilationContext =>
            {
                string? assemblyName = compilationContext.Compilation.AssemblyName;
                if (!string.Equals(assemblyName, "Assembly-CSharp", StringComparison.Ordinal) &&
                    !string.Equals(assemblyName, "Assembly-CSharp-Editor", StringComparison.Ordinal))
                {
                    return;
                }

                INamedTypeSymbol? unityObjectSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.Object");
                INamedTypeSymbol? eventBusSymbol = compilationContext.Compilation.GetTypeByMetadataName("EventBus`1");

                if (unityObjectSymbol != null)
                {
                    compilationContext.RegisterSyntaxNodeAction(
                        ctx => AnalyzeConditionalAccess(ctx, unityObjectSymbol),
                        SyntaxKind.ConditionalAccessExpression);

                    compilationContext.RegisterSyntaxNodeAction(
                        ctx => AnalyzeCoalesceExpression(ctx, unityObjectSymbol),
                        SyntaxKind.CoalesceExpression);

                    compilationContext.RegisterSyntaxNodeAction(
                        ctx => AnalyzeCoalesceAssignment(ctx, unityObjectSymbol),
                        SyntaxKind.CoalesceAssignmentExpression);
                }

                if (eventBusSymbol != null)
                {
                    compilationContext.RegisterSyntaxNodeAction(
                        ctx => AnalyzeInvocation(ctx, eventBusSymbol),
                        SyntaxKind.InvocationExpression);
                }

                if (string.Equals(assemblyName, "Assembly-CSharp", StringComparison.Ordinal))
                {
                    compilationContext.RegisterSyntaxNodeAction(
                        AnalyzeLayerDependency,
                        SyntaxKind.IdentifierName,
                        SyntaxKind.GenericName);
                }
            });
        }

        private static void AnalyzeConditionalAccess(SyntaxNodeAnalysisContext context, INamedTypeSymbol unityObjectSymbol)
        {
            if (IsExcludedSourcePath(context.Node.SyntaxTree.FilePath))
            {
                return;
            }

            var conditionalAccess = (ConditionalAccessExpressionSyntax)context.Node;
            ITypeSymbol? targetType = context.SemanticModel.GetTypeInfo(conditionalAccess.Expression, context.CancellationToken).Type;
            if (!DerivesFromUnityObject(targetType, unityObjectSymbol))
            {
                return;
            }

            string op = conditionalAccess.WhenNotNull is ElementBindingExpressionSyntax ? "?[]" : "?.";
            string typeName = targetType!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            context.ReportDiagnostic(Diagnostic.Create(
                FakeNullRule,
                conditionalAccess.OperatorToken.GetLocation(),
                typeName,
                op));
        }

        private static void AnalyzeCoalesceExpression(SyntaxNodeAnalysisContext context, INamedTypeSymbol unityObjectSymbol)
        {
            if (IsExcludedSourcePath(context.Node.SyntaxTree.FilePath))
            {
                return;
            }

            var binaryExpr = (BinaryExpressionSyntax)context.Node;
            ITypeSymbol? leftType = context.SemanticModel.GetTypeInfo(binaryExpr.Left, context.CancellationToken).Type;
            if (!DerivesFromUnityObject(leftType, unityObjectSymbol))
            {
                return;
            }

            string typeName = leftType!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            context.ReportDiagnostic(Diagnostic.Create(
                FakeNullRule,
                binaryExpr.OperatorToken.GetLocation(),
                typeName,
                "??"));
        }

        private static void AnalyzeCoalesceAssignment(SyntaxNodeAnalysisContext context, INamedTypeSymbol unityObjectSymbol)
        {
            if (IsExcludedSourcePath(context.Node.SyntaxTree.FilePath))
            {
                return;
            }

            var assignExpr = (AssignmentExpressionSyntax)context.Node;
            ITypeSymbol? leftType = context.SemanticModel.GetTypeInfo(assignExpr.Left, context.CancellationToken).Type;
            if (!DerivesFromUnityObject(leftType, unityObjectSymbol))
            {
                return;
            }

            string typeName = leftType!.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
            context.ReportDiagnostic(Diagnostic.Create(
                FakeNullRule,
                assignExpr.OperatorToken.GetLocation(),
                typeName,
                "??="));
        }

        private static void AnalyzeInvocation(SyntaxNodeAnalysisContext context, INamedTypeSymbol eventBusSymbol)
        {
            string filePath = context.Node.SyntaxTree.FilePath;
            if (IsExcludedSourcePath(filePath) ||
                filePath.EndsWith("EventBus.cs", StringComparison.OrdinalIgnoreCase))
            {
                return;
            }

            var invocation = (InvocationExpressionSyntax)context.Node;
            if (context.SemanticModel.GetSymbolInfo(invocation, context.CancellationToken).Symbol is not IMethodSymbol methodSymbol)
            {
                return;
            }

            if (!string.Equals(methodSymbol.Name, "Invoke", StringComparison.Ordinal))
            {
                return;
            }

            INamedTypeSymbol? containingType = methodSymbol.ContainingType;
            if (containingType == null ||
                !SymbolEqualityComparer.Default.Equals(containingType.OriginalDefinition, eventBusSymbol))
            {
                return;
            }

            string display = $"{containingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)}.{methodSymbol.Name}";
            context.ReportDiagnostic(Diagnostic.Create(
                EventBusInvokeRule,
                invocation.GetLocation(),
                display));
        }

        private static bool DerivesFromUnityObject(ITypeSymbol? type, INamedTypeSymbol unityObjectSymbol)
        {
            if (type == null)
            {
                return false;
            }

            if (type is ITypeParameterSymbol typeParam)
            {
                foreach (ITypeSymbol constraint in typeParam.ConstraintTypes)
                {
                    if (DerivesFromUnityObject(constraint, unityObjectSymbol))
                    {
                        return true;
                    }
                }
                return false;
            }

            ITypeSymbol? current = type;
            while (current != null)
            {
                if (SymbolEqualityComparer.Default.Equals(current, unityObjectSymbol))
                {
                    return true;
                }
                current = current.BaseType;
            }

            return false;
        }

        private static void AnalyzeLayerDependency(SyntaxNodeAnalysisContext context)
        {
            string sourceFilePath = context.Node.SyntaxTree.FilePath;
            if (IsExcludedSourcePath(sourceFilePath))
            {
                return;
            }

            ArchitectureLayer sourceLayer = ClassifyLayer(sourceFilePath);
            if (sourceLayer != ArchitectureLayer.Core &&
                sourceLayer != ArchitectureLayer.Data &&
                sourceLayer != ArchitectureLayer.WorldCombat &&
                sourceLayer != ArchitectureLayer.Input)
            {
                return;
            }

            // MemberAccessExpression의 오른쪽 이름(예: foo.Bar의 Bar)은 타입 심볼이 아닌 경우 중복 보고 방지를 위해 건너뜀
            if (context.Node.Parent is MemberAccessExpressionSyntax memberAccess &&
                memberAccess.Name == context.Node)
            {
                ISymbol? memberSym = context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol;
                if (memberSym is not INamedTypeSymbol)
                {
                    return;
                }
            }

            ISymbol? symbol = context.SemanticModel.GetSymbolInfo(context.Node, context.CancellationToken).Symbol;
            if (symbol == null)
            {
                return;
            }

            INamedTypeSymbol? targetType = symbol as INamedTypeSymbol;
            if (targetType == null &&
                (symbol is IMethodSymbol || symbol is IPropertySymbol || symbol is IFieldSymbol || symbol is IEventSymbol))
            {
                targetType = symbol.ContainingType;
            }

            if (targetType == null)
            {
                return;
            }

            INamedTypeSymbol originalType = targetType.OriginalDefinition;
            ArchitectureLayer targetLayer = GetSymbolLayer(originalType);
            if (targetLayer == ArchitectureLayer.Unknown ||
                !IsForbiddenLayerDependency(sourceLayer, targetLayer))
            {
                return;
            }

            context.ReportDiagnostic(Diagnostic.Create(
                LayerDependencyRule,
                context.Node.GetLocation(),
                sourceLayer.ToString(),
                targetLayer.ToString(),
                originalType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)));
        }

        private static ArchitectureLayer GetSymbolLayer(INamedTypeSymbol typeSymbol)
        {
            ImmutableArray<Location> locations = typeSymbol.Locations;
            for (int i = 0; i < locations.Length; i++)
            {
                Location loc = locations[i];
                if (!loc.IsInSource || loc.SourceTree == null)
                {
                    continue;
                }

                ArchitectureLayer layer = ClassifyLayer(loc.SourceTree.FilePath);
                if (layer != ArchitectureLayer.Unknown)
                {
                    return layer;
                }
            }

            return ArchitectureLayer.Unknown;
        }

        private static bool IsForbiddenLayerDependency(ArchitectureLayer source, ArchitectureLayer target)
        {
            switch (source)
            {
                case ArchitectureLayer.Core:
                    return target != ArchitectureLayer.Core;

                case ArchitectureLayer.Data:
                    return target != ArchitectureLayer.Core && target != ArchitectureLayer.Data;

                case ArchitectureLayer.WorldCombat:
                    return target == ArchitectureLayer.UI;

                case ArchitectureLayer.Input:
                    return target == ArchitectureLayer.Managers ||
                           target == ArchitectureLayer.WorldCombat ||
                           target == ArchitectureLayer.World ||
                           target == ArchitectureLayer.UI;

                default:
                    return false;
            }
        }

        private static ArchitectureLayer ClassifyLayer(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return ArchitectureLayer.Unknown;
            }

            string normalized = filePath!.Replace('\\', '/');
            int scriptsIdx = normalized.IndexOf("/Assets/Scripts/", StringComparison.OrdinalIgnoreCase);
            if (scriptsIdx < 0)
            {
                return ArchitectureLayer.Unknown;
            }

            string relative = normalized.Substring(scriptsIdx + "/Assets/Scripts/".Length);
            if (relative.StartsWith("Core/", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(relative, "Enums.cs", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.Core;
            }
            if (relative.StartsWith("Data/", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.Data;
            }
            if (relative.StartsWith("World/Combat/", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.WorldCombat;
            }
            if (relative.StartsWith("World/", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.World;
            }
            if (relative.StartsWith("Managers/", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.Managers;
            }
            if (relative.StartsWith("UI/", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.UI;
            }
            if (relative.StartsWith("Input/", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.Input;
            }
            if (relative.StartsWith("Lua/", StringComparison.OrdinalIgnoreCase))
            {
                return ArchitectureLayer.Lua;
            }

            return ArchitectureLayer.Unknown;
        }

        private static bool IsExcludedSourcePath(string? filePath)
        {
            if (string.IsNullOrEmpty(filePath))
            {
                return false;
            }

            string normalized = filePath!.Replace('\\', '/');
            return normalized.IndexOf("/XLua/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   normalized.IndexOf("/YamlDotNet/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   normalized.IndexOf("/TextMesh Pro/", StringComparison.OrdinalIgnoreCase) >= 0 ||
                   normalized.IndexOf("/Plugins/", StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
