using System.Windows;
using System.Windows.Media;
using PhotoOrganizer.Core.Review;

namespace PhotoOrganizer.App.Review;

/// <summary>
/// The thin line along the edge of the review: every Photo of the Session in order, Kept green, Rejected red,
/// Undecided grey, and a white sliver at the current Photo. Drawn as runs of one decision, not one shape per Photo.
/// </summary>
sealed class ProgressLine : FrameworkElement
{
    const double MinimumSliver = 3;

    ReviewState? review;

    public void Show(ReviewState review)
    {
        this.review = review;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double width = ActualWidth, height = ActualHeight;
        dc.DrawRectangle((Brush)FindResource("UndecidedTrack"), null, new Rect(0, 0, width, height));
        if (review == null || width <= 0) return;

        int n = review.Photos.Count;
        double perPhoto = width / n;
        for (int start = 0; start < n;)
        {
            var decision = review.DecisionOf(start);
            int end = start + 1;
            while (end < n && review.DecisionOf(end) == decision) end++;
            if (decision != Decision.Undecided)
            {
                var brush = (Brush)FindResource(decision == Decision.Kept ? "Kept" : "RejectedFill");
                dc.DrawRectangle(brush, null, new Rect(start * perPhoto, 0, (end - start) * perPhoto, height));
            }
            start = end;
        }

        double sliver = Math.Max(MinimumSliver, width * 0.004);
        double x = Math.Clamp((review.Current + 0.5) * perPhoto - sliver / 2, 0, Math.Max(0, width - sliver));
        dc.DrawRectangle(Brushes.White, null, new Rect(x, 0, sliver, height));
    }
}
