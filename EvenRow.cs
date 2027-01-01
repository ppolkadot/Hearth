using System.Windows;
using System.Windows.Controls;

namespace Hearth;

/// <summary>
/// Shows its children side by side, all with the same room as long as each of them fits. One that needs more gets it, and the others share the rest.
/// How wide a name is depends on the fonts of the PC, so no fixed room is right everywhere.
/// </summary>
sealed class EvenRow:Panel
{
    protected override Size MeasureOverride(Size room){
        double width=0,height=0;
        foreach(UIElement child in InternalChildren){
            child.Measure(new(double.PositiveInfinity,room.Height));
            width+=child.DesiredSize.Width;
            height=Math.Max(height,child.DesiredSize.Height);
        }
        return new(width,height);
    }
    protected override Size ArrangeOverride(Size room){
        var shown=InternalChildren.Cast<UIElement>().Where(child=>child.Visibility!=Visibility.Collapsed).ToArray();
        double rest=room.Width,x=0;
        int sharing=shown.Length;
        foreach(double need in shown.Select(child=>child.DesiredSize.Width).OrderDescending()){
            if(need*sharing<=rest)break;
            rest-=need;sharing--;
        }
        foreach(var child in shown){
            // Nobody shares when even the needs are more than the room. They go on at the side then, where the page can be scrolled to.
            double width=Math.Max(child.DesiredSize.Width,sharing>0?rest/sharing:0);
            child.Arrange(new(x,0,width,room.Height));
            x+=width;
        }
        return room;
    }
}
