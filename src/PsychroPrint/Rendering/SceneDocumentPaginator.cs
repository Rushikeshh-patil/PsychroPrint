using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;

namespace PsychroPrint.Rendering;

public sealed class SceneDocumentPaginator(ChartScene scene) : DocumentPaginator
{
    private const double PointsToDip = 96.0 / 72.0;

    public override bool IsPageCountValid => true;
    public override int PageCount => 1;
    public override IDocumentPaginatorSource? Source => null;

    public override Size PageSize
    {
        get => new(scene.PageWidth * PointsToDip, scene.PageHeight * PointsToDip);
        set { }
    }

    public override DocumentPage GetPage(int pageNumber)
    {
        if (pageNumber != 0)
            return DocumentPage.Missing;

        var visual = WpfSceneRenderer.CreateDrawingVisual(scene, PointsToDip);
        return new DocumentPage(visual, PageSize, new Rect(PageSize), new Rect(PageSize));
    }
}
