namespace CppSpy.App.Documents;

public interface IDocumentView
{
    string Key { get; }

    string Title { get; }

    void RefreshContent();
}
