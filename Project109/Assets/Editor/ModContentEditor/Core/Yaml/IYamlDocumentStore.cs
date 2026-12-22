using Project109.ModContentEditor.Core.IO;

namespace Project109.ModContentEditor.Core.Yaml
{
    /// <summary>
    /// YAML 문서 직렬화/역직렬화 및 파일 로드/저장 계약입니다.
    /// 추후 AST 패치 방식(B-1안)으로 전환할 경우 이 인터페이스의 구현체만 교체합니다.
    /// </summary>
    public interface IYamlDocumentStore
    {
        T Deserialize<T>(string yaml) where T : class;
        string Serialize<T>(T model) where T : class;

        T Load<T>(IModFileSystem fileSystem, string path) where T : class;
        void Save<T>(IModFileSystem fileSystem, string path, T model) where T : class;
    }
}
