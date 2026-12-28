using System;
using System.Collections.Generic;
using System.Collections.Immutable;
using System.Threading;
using Microsoft.CodeAnalysis;
using Microsoft.CodeAnalysis.CSharp;
using Microsoft.CodeAnalysis.CSharp.Syntax;
using Microsoft.CodeAnalysis.Diagnostics;
using Microsoft.CodeAnalysis.Operations;

namespace EventBinderGenerator
{
    /// <summary>
    /// Project109 컴파일 타임 아키텍처·성능 규칙 Roslyn DiagnosticAnalyzer입니다.
    /// - P109001: UnityEngine.Object 파생 타입의 Fake Null 연산자(?. / ?[] / ?? / ??=) 사용 차단
    /// - P109002: 클로저 할당을 유발하는 EventBus&lt;T&gt;.Invoke 호출 차단 (정적 Dispatcher 사용 강제)
    /// - P109003: 폴더 계층 기반 금지 역참조(Core/Data/World/Input 계층 경계 위반) 컴파일 타임 차단
    /// - P109004: UIPanelBase 파생 클래스의 OnOpen/OnClose/OnDisable 내 base 호출 누락 차단
    /// - P109005: UnityEngine.Renderer.material / materials 직접 접근(머티리얼 암묵 복제 누수) 차단
    /// - P109006: 정적 캐시에 HideFlags.HideAndDontSave/DontSave 리소스를 보관하는 런타임 타입의 해제 훅 누락 차단
    /// </summary>
    [DiagnosticAnalyzer(LanguageNames.CSharp)]
    public sealed class Project109ArchitectureAnalyzer : DiagnosticAnalyzer
    {
        public const string FakeNullDiagnosticId = "P109001";
        public const string EventBusInvokeDiagnosticId = "P109002";
        public const string LayerDependencyDiagnosticId = "P109003";
        public const string UIPanelLifecycleBaseCallDiagnosticId = "P109004";
        public const string RendererMaterialAccessDiagnosticId = "P109005";
        public const string StaticHideAndDontSaveCleanupDiagnosticId = "P109006";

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

        private static readonly DiagnosticDescriptor UIPanelLifecycleBaseCallRule = new DiagnosticDescriptor(
            id: UIPanelLifecycleBaseCallDiagnosticId,
            title: "UIPanelBase 라이프사이클 base 호출 필수",
            messageFormat: "UIPanelBase 파생 클래스 '{0}'의 '{1}()' 메서드는 모든 정상 종료 경로에서 'base.{1}()'을(를) 호출해야 합니다. 공통 열림 모션 취소·복원 및 라이프사이클 정리 누락을 방지하세요.",
            category: "Project109.Architecture",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "UIPanelBase 파생 패널이 OnOpen/OnClose/OnDisable에서 base 호출을 누락하면 공통 열림 모션 취소·복원 및 라이프사이클 정리가 건너뛰어집니다.");

        private static readonly DiagnosticDescriptor RendererMaterialAccessRule = new DiagnosticDescriptor(
            id: RendererMaterialAccessDiagnosticId,
            title: "Renderer.material / materials 직접 접근 금지",
            messageFormat: "'{0}.{1}' 직접 접근은 머티리얼 인스턴스를 암묵 복제하여 네이티브 메모리 누수와 EditMode 오류를 유발합니다. 'sharedMaterial(s)' 또는 'MaterialPropertyBlock'을 사용하세요.",
            category: "Project109.Performance",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "UnityEngine.Renderer.material 및 materials 접근 대신 sharedMaterial/sharedMaterials, MaterialPropertyBlock, 또는 명시적 new Material + OnDestroy 해제를 사용해야 합니다.");

        private static readonly DiagnosticDescriptor StaticHideAndDontSaveCleanupRule = new DiagnosticDescriptor(
            id: StaticHideAndDontSaveCleanupDiagnosticId,
            title: "정적 HideAndDontSave 리소스 캐시 해제 누락",
            messageFormat: "정적 캐시에 HideFlags.HideAndDontSave/DontSave 리소스를 보관하는 타입 '{0}'에 누수 방지 정리가 누락되었습니다({1}). Destroy/DestroyImmediate(또는 ImageLoader.DestroySpriteAndTexture)와 SubsystemRegistration + Application.quitting 훅을 모두 구현하세요.",
            category: "Project109.Performance",
            defaultSeverity: DiagnosticSeverity.Error,
            isEnabledByDefault: true,
            description: "HideFlags.HideAndDontSave/DontSave/DontUnloadUnusedAsset 리소스를 정적 필드에 캐싱하는 런타임 타입은 도메인 리로드·앱 종료 시 네이티브 메모리 누수를 막기 위해 명시적 파괴와 SubsystemRegistration·Application.quitting 훅을 함께 구현해야 합니다.");

        public override ImmutableArray<DiagnosticDescriptor> SupportedDiagnostics =>
            ImmutableArray.Create(
                FakeNullRule,
                EventBusInvokeRule,
                LayerDependencyRule,
                UIPanelLifecycleBaseCallRule,
                RendererMaterialAccessRule,
                StaticHideAndDontSaveCleanupRule);

        public override void Initialize(AnalysisContext context)
        {
            context.ConfigureGeneratedCodeAnalysis(GeneratedCodeAnalysisFlags.None);
            context.EnableConcurrentExecution();

            context.RegisterCompilationStartAction(compilationContext =>
            {
                string? assemblyName = compilationContext.Compilation.AssemblyName;
                bool isRuntimeAssembly = string.Equals(assemblyName, "Assembly-CSharp", StringComparison.Ordinal);
                bool isEditorAssembly = string.Equals(assemblyName, "Assembly-CSharp-Editor", StringComparison.Ordinal);
                if (!isRuntimeAssembly && !isEditorAssembly)
                {
                    return;
                }

                INamedTypeSymbol? unityObjectSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.Object");
                INamedTypeSymbol? eventBusSymbol = compilationContext.Compilation.GetTypeByMetadataName("EventBus`1");
                INamedTypeSymbol? uiPanelBaseSymbol = compilationContext.Compilation.GetTypeByMetadataName("UIPanelBase");
                INamedTypeSymbol? rendererSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.Renderer");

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

                if (uiPanelBaseSymbol != null)
                {
                    compilationContext.RegisterSyntaxNodeAction(
                        ctx => AnalyzeUIPanelLifecycleOverride(ctx, uiPanelBaseSymbol),
                        SyntaxKind.MethodDeclaration);
                }

                if (rendererSymbol != null)
                {
                    compilationContext.RegisterOperationAction(
                        ctx => AnalyzeRendererMaterialAccess(ctx, rendererSymbol),
                        OperationKind.PropertyReference);
                }

                if (isRuntimeAssembly)
                {
                    compilationContext.RegisterSyntaxNodeAction(
                        AnalyzeLayerDependency,
                        SyntaxKind.IdentifierName,
                        SyntaxKind.GenericName);

                    INamedTypeSymbol? hideFlagsSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.HideFlags");
                    if (unityObjectSymbol != null && hideFlagsSymbol != null)
                    {
                        INamedTypeSymbol? componentSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.Component");
                        INamedTypeSymbol? applicationSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.Application");
                        INamedTypeSymbol? runtimeInitAttrSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.RuntimeInitializeOnLoadMethodAttribute");
                        INamedTypeSymbol? runtimeLoadTypeSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.RuntimeInitializeLoadType");
                        INamedTypeSymbol? imageLoaderSymbol = compilationContext.Compilation.GetTypeByMetadataName("ImageLoader");
                        INamedTypeSymbol? resourcesSymbol = compilationContext.Compilation.GetTypeByMetadataName("UnityEngine.Resources");

                        int dontUnloadMask = GetEnumMemberIntValue(hideFlagsSymbol, "DontUnloadUnusedAsset", 32);
                        int subsystemRegistrationValue = runtimeLoadTypeSymbol != null
                            ? GetEnumMemberIntValue(runtimeLoadTypeSymbol, "SubsystemRegistration", 4)
                            : 4;

                        RegisterStaticHideAndDontSaveAnalysis(
                            compilationContext,
                            unityObjectSymbol,
                            componentSymbol,
                            hideFlagsSymbol,
                            applicationSymbol,
                            runtimeInitAttrSymbol,
                            imageLoaderSymbol,
                            resourcesSymbol,
                            dontUnloadMask,
                            subsystemRegistrationValue);
                    }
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

        // =====================================================================
        // P109004: UIPanelBase 라이프사이클 base 호출 강제
        // =====================================================================

        private readonly struct BaseCallFlowResult
        {
            public static readonly BaseCallFlowResult UnsafeReturn = new BaseCallFlowResult(false, false, false);

            public readonly bool AllReturnsSafe;
            public readonly bool CanFallThrough;
            public readonly bool CalledOnFallThrough;

            public BaseCallFlowResult(bool allReturnsSafe, bool canFallThrough, bool calledOnFallThrough)
            {
                AllReturnsSafe = allReturnsSafe;
                CanFallThrough = canFallThrough;
                CalledOnFallThrough = calledOnFallThrough;
            }
        }

        private static void AnalyzeUIPanelLifecycleOverride(
            SyntaxNodeAnalysisContext context,
            INamedTypeSymbol uiPanelBaseSymbol)
        {
            if (IsExcludedSourcePath(context.Node.SyntaxTree.FilePath))
            {
                return;
            }

            var methodDecl = (MethodDeclarationSyntax)context.Node;
            string methodName = methodDecl.Identifier.ValueText;
            if (!string.Equals(methodName, "OnOpen", StringComparison.Ordinal) &&
                !string.Equals(methodName, "OnClose", StringComparison.Ordinal) &&
                !string.Equals(methodName, "OnDisable", StringComparison.Ordinal))
            {
                return;
            }

            if (methodDecl.ParameterList.Parameters.Count != 0)
            {
                return;
            }

            if (methodDecl.Body == null && methodDecl.ExpressionBody == null)
            {
                return;
            }

            IMethodSymbol? methodSymbol = context.SemanticModel.GetDeclaredSymbol(methodDecl, context.CancellationToken);
            if (methodSymbol == null ||
                methodSymbol.IsStatic ||
                methodSymbol.IsAbstract ||
                methodSymbol.Parameters.Length != 0 ||
                methodSymbol.ExplicitInterfaceImplementations.Length > 0)
            {
                return;
            }

            INamedTypeSymbol? containingType = methodSymbol.ContainingType;
            if (containingType == null || !IsStrictDerivedType(containingType, uiPanelBaseSymbol))
            {
                return;
            }

            bool isValid;
            if (methodDecl.ExpressionBody != null)
            {
                isValid = methodDecl.ExpressionBody.Expression is ThrowExpressionSyntax ||
                          ContainsDirectBaseCall(
                              methodDecl.ExpressionBody.Expression,
                              methodName,
                              uiPanelBaseSymbol,
                              context.SemanticModel,
                              context.CancellationToken);
            }
            else
            {
                BaseCallFlowResult result = EvaluateBaseCallFlow(
                    methodDecl.Body!,
                    calledBefore: false,
                    methodName,
                    uiPanelBaseSymbol,
                    context.SemanticModel,
                    context.CancellationToken);

                isValid = result.AllReturnsSafe && (!result.CanFallThrough || result.CalledOnFallThrough);
            }

            if (!isValid)
            {
                string typeDisplay = containingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);
                context.ReportDiagnostic(Diagnostic.Create(
                    UIPanelLifecycleBaseCallRule,
                    methodDecl.Identifier.GetLocation(),
                    typeDisplay,
                    methodName));
            }
        }

        private static BaseCallFlowResult EvaluateBaseCallFlow(
            StatementSyntax statement,
            bool calledBefore,
            string methodName,
            INamedTypeSymbol uiPanelBaseSymbol,
            SemanticModel semanticModel,
            CancellationToken ct)
        {
            switch (statement)
            {
                case BlockSyntax block:
                {
                    bool called = calledBefore;
                    bool reachable = true;
                    foreach (StatementSyntax inner in block.Statements)
                    {
                        if (!reachable)
                        {
                            break;
                        }

                        BaseCallFlowResult step = EvaluateBaseCallFlow(inner, called, methodName, uiPanelBaseSymbol, semanticModel, ct);
                        if (!step.AllReturnsSafe)
                        {
                            return BaseCallFlowResult.UnsafeReturn;
                        }

                        called = step.CalledOnFallThrough;
                        reachable = step.CanFallThrough;
                    }

                    return new BaseCallFlowResult(true, reachable, called);
                }

                case ExpressionStatementSyntax exprStmt:
                {
                    bool calledNow = calledBefore ||
                                     ContainsDirectBaseCall(exprStmt.Expression, methodName, uiPanelBaseSymbol, semanticModel, ct);
                    return new BaseCallFlowResult(true, true, calledNow);
                }

                case ReturnStatementSyntax _:
                    return new BaseCallFlowResult(allReturnsSafe: calledBefore, canFallThrough: false, calledOnFallThrough: false);

                case ThrowStatementSyntax _:
                    return new BaseCallFlowResult(allReturnsSafe: true, canFallThrough: false, calledOnFallThrough: false);

                case IfStatementSyntax ifStmt:
                {
                    BaseCallFlowResult thenRes = EvaluateBaseCallFlow(ifStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);
                    BaseCallFlowResult elseRes = ifStmt.Else != null
                        ? EvaluateBaseCallFlow(ifStmt.Else.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct)
                        : new BaseCallFlowResult(true, true, calledBefore);

                    return CombineParallelBranches(thenRes, elseRes);
                }

                case TryStatementSyntax tryStmt:
                {
                    BaseCallFlowResult finallyRes = tryStmt.Finally != null
                        ? EvaluateBaseCallFlow(tryStmt.Finally.Block, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct)
                        : new BaseCallFlowResult(true, true, calledBefore);

                    bool finallyGuaranteesCall = tryStmt.Finally != null &&
                                                 finallyRes.AllReturnsSafe &&
                                                 (!finallyRes.CanFallThrough || finallyRes.CalledOnFallThrough);

                    if (finallyGuaranteesCall)
                    {
                        // finally가 base 호출을 보장(또는 정상 종료 불가)하면 try/catch 내부의 모든 return/정상 종료도 안전
                        BaseCallFlowResult tryBodyRes = EvaluateBaseCallFlow(tryStmt.Block, calledBefore: true, methodName, uiPanelBaseSymbol, semanticModel, ct);
                        bool anyCanFallThrough = tryBodyRes.CanFallThrough;
                        foreach (CatchClauseSyntax catchClause in tryStmt.Catches)
                        {
                            BaseCallFlowResult catchRes = EvaluateBaseCallFlow(catchClause.Block, calledBefore: true, methodName, uiPanelBaseSymbol, semanticModel, ct);
                            anyCanFallThrough |= catchRes.CanFallThrough;
                        }

                        bool combinedFallThrough = anyCanFallThrough && finallyRes.CanFallThrough;
                        return new BaseCallFlowResult(true, combinedFallThrough, combinedFallThrough);
                    }

                    BaseCallFlowResult combined = EvaluateBaseCallFlow(tryStmt.Block, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);
                    foreach (CatchClauseSyntax catchClause in tryStmt.Catches)
                    {
                        BaseCallFlowResult catchRes = EvaluateBaseCallFlow(catchClause.Block, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);
                        combined = CombineParallelBranches(combined, catchRes);
                    }

                    if (!combined.AllReturnsSafe)
                    {
                        return BaseCallFlowResult.UnsafeReturn;
                    }

                    if (tryStmt.Finally != null && combined.CanFallThrough)
                    {
                        BaseCallFlowResult postFinally = EvaluateBaseCallFlow(
                            tryStmt.Finally.Block,
                            combined.CalledOnFallThrough,
                            methodName,
                            uiPanelBaseSymbol,
                            semanticModel,
                            ct);
                        return new BaseCallFlowResult(
                            postFinally.AllReturnsSafe,
                            postFinally.CanFallThrough,
                            postFinally.CalledOnFallThrough);
                    }

                    return combined;
                }

                case SwitchStatementSyntax switchStmt:
                    return EvaluateSwitchStatement(switchStmt, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case ForStatementSyntax forStmt:
                    return EvaluateLoopStatement(forStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case CommonForEachStatementSyntax forEachStmt:
                    return EvaluateLoopStatement(forEachStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case WhileStatementSyntax whileStmt:
                    return EvaluateLoopStatement(whileStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case DoStatementSyntax doStmt:
                    return EvaluateLoopStatement(doStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case UsingStatementSyntax usingStmt:
                    return EvaluateBaseCallFlow(usingStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case LockStatementSyntax lockStmt:
                    return EvaluateBaseCallFlow(lockStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case FixedStatementSyntax fixedStmt:
                    return EvaluateBaseCallFlow(fixedStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case CheckedStatementSyntax checkedStmt:
                    return EvaluateBaseCallFlow(checkedStmt.Block, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case UnsafeStatementSyntax unsafeStmt:
                    return EvaluateBaseCallFlow(unsafeStmt.Block, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case LabeledStatementSyntax labeledStmt:
                    return EvaluateBaseCallFlow(labeledStmt.Statement, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);

                case LocalFunctionStatementSyntax _:
                    // 로컬 함수 선언은 즉시 실행되지 않으므로 내부 base 호출을 무시
                    return new BaseCallFlowResult(true, true, calledBefore);

                default:
                    return new BaseCallFlowResult(true, true, calledBefore);
            }
        }

        private static BaseCallFlowResult EvaluateLoopStatement(
            StatementSyntax body,
            bool calledBefore,
            string methodName,
            INamedTypeSymbol uiPanelBaseSymbol,
            SemanticModel semanticModel,
            CancellationToken ct)
        {
            BaseCallFlowResult bodyRes = EvaluateBaseCallFlow(body, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);
            if (!bodyRes.AllReturnsSafe)
            {
                return BaseCallFlowResult.UnsafeReturn;
            }

            // 루프는 0회 실행되거나 break로 조기 이탈할 수 있으므로 보수적으로 이전 상태(calledBefore) 유지
            return new BaseCallFlowResult(true, true, calledBefore);
        }

        private static BaseCallFlowResult EvaluateSwitchStatement(
            SwitchStatementSyntax switchStmt,
            bool calledBefore,
            string methodName,
            INamedTypeSymbol uiPanelBaseSymbol,
            SemanticModel semanticModel,
            CancellationToken ct)
        {
            bool hasDefault = false;
            bool hasAnySection = false;
            BaseCallFlowResult combined = default;

            foreach (SwitchSectionSyntax section in switchStmt.Sections)
            {
                foreach (SwitchLabelSyntax label in section.Labels)
                {
                    if (label is DefaultSwitchLabelSyntax ||
                        (label is CasePatternSwitchLabelSyntax patternLabel &&
                         patternLabel.WhenClause == null &&
                         (patternLabel.Pattern is DiscardPatternSyntax || patternLabel.Pattern is VarPatternSyntax)))
                    {
                        hasDefault = true;
                        break;
                    }
                }

                BaseCallFlowResult sectionRes = EvaluateSwitchSection(section, calledBefore, methodName, uiPanelBaseSymbol, semanticModel, ct);
                if (!hasAnySection)
                {
                    combined = sectionRes;
                    hasAnySection = true;
                }
                else
                {
                    combined = CombineParallelBranches(combined, sectionRes);
                }
            }

            if (!hasAnySection)
            {
                return new BaseCallFlowResult(true, true, calledBefore);
            }

            if (!hasDefault)
            {
                combined = CombineParallelBranches(combined, new BaseCallFlowResult(true, true, calledBefore));
            }

            return combined;
        }

        private static BaseCallFlowResult EvaluateSwitchSection(
            SwitchSectionSyntax section,
            bool calledBefore,
            string methodName,
            INamedTypeSymbol uiPanelBaseSymbol,
            SemanticModel semanticModel,
            CancellationToken ct)
        {
            bool called = calledBefore;
            bool reachable = true;
            foreach (StatementSyntax stmt in section.Statements)
            {
                if (!reachable)
                {
                    break;
                }

                if (stmt is BreakStatementSyntax)
                {
                    return new BaseCallFlowResult(true, true, called);
                }

                if (stmt is GotoStatementSyntax)
                {
                    return new BaseCallFlowResult(true, true, calledBefore);
                }

                BaseCallFlowResult step = EvaluateBaseCallFlow(stmt, called, methodName, uiPanelBaseSymbol, semanticModel, ct);
                if (!step.AllReturnsSafe)
                {
                    return BaseCallFlowResult.UnsafeReturn;
                }

                called = step.CalledOnFallThrough;
                reachable = step.CanFallThrough;
            }

            return new BaseCallFlowResult(true, reachable, called);
        }

        private static BaseCallFlowResult CombineParallelBranches(BaseCallFlowResult first, BaseCallFlowResult second)
        {
            bool allReturnsSafe = first.AllReturnsSafe && second.AllReturnsSafe;
            bool canFallThrough = first.CanFallThrough || second.CanFallThrough;
            bool calledOnFallThrough;

            if (first.CanFallThrough && second.CanFallThrough)
            {
                calledOnFallThrough = first.CalledOnFallThrough && second.CalledOnFallThrough;
            }
            else if (first.CanFallThrough)
            {
                calledOnFallThrough = first.CalledOnFallThrough;
            }
            else if (second.CanFallThrough)
            {
                calledOnFallThrough = second.CalledOnFallThrough;
            }
            else
            {
                calledOnFallThrough = false;
            }

            return new BaseCallFlowResult(allReturnsSafe, canFallThrough, calledOnFallThrough);
        }

        private static bool ContainsDirectBaseCall(
            ExpressionSyntax expression,
            string methodName,
            INamedTypeSymbol uiPanelBaseSymbol,
            SemanticModel semanticModel,
            CancellationToken ct)
        {
            foreach (SyntaxNode node in expression.DescendantNodesAndSelf(n => !(n is AnonymousFunctionExpressionSyntax)))
            {
                if (node is not InvocationExpressionSyntax invocation)
                {
                    continue;
                }

                if (invocation.ArgumentList.Arguments.Count != 0)
                {
                    continue;
                }

                if (invocation.Expression is not MemberAccessExpressionSyntax memberAccess ||
                    memberAccess.Expression is not BaseExpressionSyntax ||
                    !string.Equals(memberAccess.Name.Identifier.ValueText, methodName, StringComparison.Ordinal))
                {
                    continue;
                }

                if (semanticModel.GetSymbolInfo(invocation, ct).Symbol is not IMethodSymbol invokedMethod)
                {
                    continue;
                }

                if (!string.Equals(invokedMethod.Name, methodName, StringComparison.Ordinal) ||
                    invokedMethod.Parameters.Length != 0 ||
                    invokedMethod.ContainingType == null)
                {
                    continue;
                }

                if (SymbolEqualityComparer.Default.Equals(invokedMethod.ContainingType, uiPanelBaseSymbol) ||
                    IsStrictDerivedType(invokedMethod.ContainingType, uiPanelBaseSymbol))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsStrictDerivedType(ITypeSymbol? type, INamedTypeSymbol baseTypeSymbol)
        {
            if (type == null)
            {
                return false;
            }

            ITypeSymbol? current = type.BaseType;
            while (current != null)
            {
                if (SymbolEqualityComparer.Default.Equals(current, baseTypeSymbol))
                {
                    return true;
                }

                current = current.BaseType;
            }

            return false;
        }

        // =====================================================================
        // P109005: UnityEngine.Renderer.material / materials 직접 접근 차단
        // =====================================================================

        private static void AnalyzeRendererMaterialAccess(
            OperationAnalysisContext context,
            INamedTypeSymbol rendererSymbol)
        {
            if (IsExcludedSourcePath(context.Operation.Syntax.SyntaxTree.FilePath))
            {
                return;
            }

            var propRef = (IPropertyReferenceOperation)context.Operation;
            // nameof(renderer.material) 내부 참조는 런타임 머티리얼 접근이 아니므로 제외
            for (IOperation? parent = propRef.Parent; parent != null; parent = parent.Parent)
            {
                if (parent is INameOfOperation)
                {
                    return;
                }
            }

            IPropertySymbol property = propRef.Property;
            if (!string.Equals(property.Name, "material", StringComparison.Ordinal) &&
                !string.Equals(property.Name, "materials", StringComparison.Ordinal))
            {
                return;
            }

            INamedTypeSymbol? containingType = property.ContainingType;
            if (containingType == null || !DerivesFromUnityObject(containingType, rendererSymbol))
            {
                return;
            }

            string receiverDisplay = propRef.Instance?.Type != null
                ? propRef.Instance.Type.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat)
                : containingType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat);

            context.ReportDiagnostic(Diagnostic.Create(
                RendererMaterialAccessRule,
                context.Operation.Syntax.GetLocation(),
                receiverDisplay,
                property.Name));
        }

        // =====================================================================
        // P109006: 정적 캐시 HideFlags.HideAndDontSave / DontSave 정리 누락 차단
        // =====================================================================

        private static void RegisterStaticHideAndDontSaveAnalysis(
            CompilationStartAnalysisContext compilationContext,
            INamedTypeSymbol unityObjectSymbol,
            INamedTypeSymbol? componentSymbol,
            INamedTypeSymbol hideFlagsSymbol,
            INamedTypeSymbol? applicationSymbol,
            INamedTypeSymbol? runtimeInitAttrSymbol,
            INamedTypeSymbol? imageLoaderSymbol,
            INamedTypeSymbol? resourcesSymbol,
            int dontUnloadMask,
            int subsystemRegistrationValue)
        {
            compilationContext.RegisterSymbolStartAction(symbolStartContext =>
            {
                var namedType = (INamedTypeSymbol)symbolStartContext.Symbol;
                if ((namedType.TypeKind != TypeKind.Class && namedType.TypeKind != TypeKind.Struct) ||
                    !HasNonExcludedSourceLocation(namedType))
                {
                    return;
                }

                if (!HasStaticUnityAssetCacheField(namedType, unityObjectSymbol, componentSymbol))
                {
                    return;
                }

                bool hasSubsystemRegistrationReset = HasSubsystemRegistrationStaticMethod(
                    namedType,
                    runtimeInitAttrSymbol,
                    subsystemRegistrationValue);

                int hasHideAndDontSave = 0;
                int hasDestroyCall = 0;
                int hasQuittingHook = 0;
                Location? firstHideFlagsLocation = null;

                symbolStartContext.RegisterOperationAction(opCtx =>
                {
                    if (IsExcludedSourcePath(opCtx.Operation.Syntax.SyntaxTree.FilePath))
                    {
                        return;
                    }

                    IOperation target;
                    IOperation value;
                    if (opCtx.Operation is ISimpleAssignmentOperation simpleAssign)
                    {
                        target = simpleAssign.Target;
                        value = simpleAssign.Value;
                    }
                    else if (opCtx.Operation is ICompoundAssignmentOperation compoundAssign)
                    {
                        target = compoundAssign.Target;
                        value = compoundAssign.Value;
                    }
                    else
                    {
                        return;
                    }

                    if (target is not IPropertyReferenceOperation propRef ||
                        !string.Equals(propRef.Property.Name, "hideFlags", StringComparison.Ordinal) ||
                        !SymbolEqualityComparer.Default.Equals(propRef.Property.ContainingType, unityObjectSymbol))
                    {
                        return;
                    }

                    if (!SetsDontUnloadHideFlag(value, hideFlagsSymbol, dontUnloadMask))
                    {
                        return;
                    }

                    Interlocked.Exchange(ref hasHideAndDontSave, 1);
                    Interlocked.CompareExchange(ref firstHideFlagsLocation, opCtx.Operation.Syntax.GetLocation(), null);
                }, OperationKind.SimpleAssignment, OperationKind.CompoundAssignment);

                symbolStartContext.RegisterOperationAction(opCtx =>
                {
                    if (Volatile.Read(ref hasDestroyCall) != 0)
                    {
                        return;
                    }

                    var invocation = (IInvocationOperation)opCtx.Operation;
                    if (IsExplicitUnityDestroyMethod(invocation.TargetMethod, unityObjectSymbol, imageLoaderSymbol, resourcesSymbol))
                    {
                        Interlocked.Exchange(ref hasDestroyCall, 1);
                    }
                }, OperationKind.Invocation);

                symbolStartContext.RegisterOperationAction(opCtx =>
                {
                    if (Volatile.Read(ref hasQuittingHook) != 0 || applicationSymbol == null)
                    {
                        return;
                    }

                    var eventAssign = (IEventAssignmentOperation)opCtx.Operation;
                    if (!eventAssign.Adds || eventAssign.EventReference is not IEventReferenceOperation eventRef)
                    {
                        return;
                    }

                    IEventSymbol ev = eventRef.Event;
                    if (SymbolEqualityComparer.Default.Equals(ev.ContainingType, applicationSymbol) &&
                        string.Equals(ev.Name, "quitting", StringComparison.Ordinal))
                    {
                        Interlocked.Exchange(ref hasQuittingHook, 1);
                    }
                }, OperationKind.EventAssignment);

                symbolStartContext.RegisterSymbolEndAction(endCtx =>
                {
                    if (Volatile.Read(ref hasHideAndDontSave) == 0)
                    {
                        return;
                    }

                    var missing = new List<string>(3);
                    if (Volatile.Read(ref hasDestroyCall) == 0)
                    {
                        missing.Add("Destroy/DestroyImmediate 호출");
                    }

                    if (!hasSubsystemRegistrationReset)
                    {
                        missing.Add("SubsystemRegistration 훅");
                    }

                    if (Volatile.Read(ref hasQuittingHook) == 0)
                    {
                        missing.Add("Application.quitting 훅");
                    }

                    if (missing.Count == 0)
                    {
                        return;
                    }

                    Location reportLoc = Volatile.Read(ref firstHideFlagsLocation)
                        ?? (namedType.Locations.Length > 0 ? namedType.Locations[0] : Location.None);

                    endCtx.ReportDiagnostic(Diagnostic.Create(
                        StaticHideAndDontSaveCleanupRule,
                        reportLoc,
                        namedType.ToDisplayString(SymbolDisplayFormat.MinimallyQualifiedFormat),
                        string.Join(", ", missing)));
                });
            }, SymbolKind.NamedType);
        }

        private static bool HasNonExcludedSourceLocation(INamedTypeSymbol namedType)
        {
            ImmutableArray<Location> locations = namedType.Locations;
            for (int i = 0; i < locations.Length; i++)
            {
                Location loc = locations[i];
                if (loc.IsInSource && loc.SourceTree != null && !IsExcludedSourcePath(loc.SourceTree.FilePath))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool HasStaticUnityAssetCacheField(
            INamedTypeSymbol namedType,
            INamedTypeSymbol unityObjectSymbol,
            INamedTypeSymbol? componentSymbol)
        {
            ImmutableArray<ISymbol> members = namedType.GetMembers();
            for (int i = 0; i < members.Length; i++)
            {
                if (members[i] is not IFieldSymbol field || !field.IsStatic || field.IsConst)
                {
                    continue;
                }

                // 이벤트 백킹 필드는 정적 리소스 캐시가 아니므로 제외
                if (field.AssociatedSymbol is IEventSymbol)
                {
                    continue;
                }

                if (ContainsUnityAssetType(field.Type, namedType, unityObjectSymbol, componentSymbol, depth: 0))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool ContainsUnityAssetType(
            ITypeSymbol? type,
            INamedTypeSymbol containingType,
            INamedTypeSymbol unityObjectSymbol,
            INamedTypeSymbol? componentSymbol,
            int depth)
        {
            if (type == null || depth > 3)
            {
                return false;
            }

            if (type is IArrayTypeSymbol arrayType)
            {
                return ContainsUnityAssetType(arrayType.ElementType, containingType, unityObjectSymbol, componentSymbol, depth + 1);
            }

            if (DerivesFromUnityObject(type, unityObjectSymbol))
            {
                // 싱글턴 자기 참조(_instance) 및 Component/MonoBehaviour 씬 참조는 정적 네이티브 에셋 캐시에서 제외
                if (SymbolEqualityComparer.Default.Equals(type, containingType))
                {
                    return false;
                }

                if (componentSymbol != null && DerivesFromUnityObject(type, componentSymbol))
                {
                    return false;
                }

                return true;
            }

            if (type is INamedTypeSymbol named)
            {
                ImmutableArray<ITypeSymbol> typeArgs = named.TypeArguments;
                for (int i = 0; i < typeArgs.Length; i++)
                {
                    if (ContainsUnityAssetType(typeArgs[i], containingType, unityObjectSymbol, componentSymbol, depth + 1))
                    {
                        return true;
                    }
                }

                bool inspectInstanceFields =
                    (named.TypeKind == TypeKind.Struct &&
                     named.SpecialType == SpecialType.None &&
                     SymbolEqualityComparer.Default.Equals(named.ContainingAssembly, containingType.ContainingAssembly)) ||
                    (named.TypeKind == TypeKind.Class &&
                     SymbolEqualityComparer.Default.Equals(named.ContainingType, containingType));

                if (inspectInstanceFields)
                {
                    ImmutableArray<ISymbol> innerMembers = named.GetMembers();
                    for (int i = 0; i < innerMembers.Length; i++)
                    {
                        if (innerMembers[i] is IFieldSymbol innerField &&
                            !innerField.IsStatic &&
                            !innerField.IsConst &&
                            !(innerField.AssociatedSymbol is IEventSymbol) &&
                            ContainsUnityAssetType(innerField.Type, containingType, unityObjectSymbol, componentSymbol, depth + 1))
                        {
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private static bool HasSubsystemRegistrationStaticMethod(
            INamedTypeSymbol namedType,
            INamedTypeSymbol? runtimeInitAttrSymbol,
            int subsystemRegistrationValue)
        {
            if (runtimeInitAttrSymbol == null)
            {
                return false;
            }

            ImmutableArray<ISymbol> members = namedType.GetMembers();
            for (int i = 0; i < members.Length; i++)
            {
                if (members[i] is not IMethodSymbol method || !method.IsStatic)
                {
                    continue;
                }

                ImmutableArray<AttributeData> attrs = method.GetAttributes();
                for (int a = 0; a < attrs.Length; a++)
                {
                    AttributeData attr = attrs[a];
                    if (!SymbolEqualityComparer.Default.Equals(attr.AttributeClass, runtimeInitAttrSymbol))
                    {
                        continue;
                    }

                    if (attr.ConstructorArguments.Length == 1 &&
                        attr.ConstructorArguments[0].Value is int loadTypeVal &&
                        loadTypeVal == subsystemRegistrationValue)
                    {
                        return true;
                    }
                }
            }

            return false;
        }

        private static bool SetsDontUnloadHideFlag(
            IOperation valueOperation,
            INamedTypeSymbol hideFlagsSymbol,
            int dontUnloadMask)
        {
            if (valueOperation.ConstantValue.HasValue &&
                valueOperation.ConstantValue.Value is int constInt)
            {
                return (constInt & dontUnloadMask) != 0;
            }

            if (IsDontUnloadHideFlagsFieldRef(valueOperation, hideFlagsSymbol, dontUnloadMask))
            {
                return true;
            }

            foreach (IOperation descendant in valueOperation.Descendants())
            {
                if (IsDontUnloadHideFlagsFieldRef(descendant, hideFlagsSymbol, dontUnloadMask))
                {
                    return true;
                }
            }

            return false;
        }

        private static bool IsDontUnloadHideFlagsFieldRef(
            IOperation operation,
            INamedTypeSymbol hideFlagsSymbol,
            int dontUnloadMask)
        {
            if (operation is not IFieldReferenceOperation fieldRef)
            {
                return false;
            }

            if (!SymbolEqualityComparer.Default.Equals(fieldRef.Field.ContainingType, hideFlagsSymbol))
            {
                return false;
            }

            return fieldRef.ConstantValue.HasValue &&
                   fieldRef.ConstantValue.Value is int fieldInt &&
                   (fieldInt & dontUnloadMask) != 0;
        }

        private static bool IsExplicitUnityDestroyMethod(
            IMethodSymbol targetMethod,
            INamedTypeSymbol unityObjectSymbol,
            INamedTypeSymbol? imageLoaderSymbol,
            INamedTypeSymbol? resourcesSymbol)
        {
            INamedTypeSymbol? containingType = targetMethod.ContainingType;
            if (containingType == null)
            {
                return false;
            }

            if (SymbolEqualityComparer.Default.Equals(containingType, unityObjectSymbol) &&
                (string.Equals(targetMethod.Name, "Destroy", StringComparison.Ordinal) ||
                 string.Equals(targetMethod.Name, "DestroyImmediate", StringComparison.Ordinal)))
            {
                return true;
            }

            if (imageLoaderSymbol != null &&
                SymbolEqualityComparer.Default.Equals(containingType, imageLoaderSymbol) &&
                string.Equals(targetMethod.Name, "DestroySpriteAndTexture", StringComparison.Ordinal))
            {
                return true;
            }

            if (resourcesSymbol != null &&
                SymbolEqualityComparer.Default.Equals(containingType, resourcesSymbol) &&
                string.Equals(targetMethod.Name, "UnloadAsset", StringComparison.Ordinal))
            {
                return true;
            }

            return false;
        }

        private static int GetEnumMemberIntValue(INamedTypeSymbol enumSymbol, string memberName, int fallbackValue)
        {
            ImmutableArray<ISymbol> members = enumSymbol.GetMembers(memberName);
            for (int i = 0; i < members.Length; i++)
            {
                if (members[i] is IFieldSymbol field &&
                    field.HasConstantValue &&
                    field.ConstantValue is int val)
                {
                    return val;
                }
            }

            return fallbackValue;
        }
    }
}
