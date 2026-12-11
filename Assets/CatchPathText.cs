using UnityEngine;

public partial class CatchPath
{
    [SerializeField] private bool hideText;

    private void LateUpdate()
    {
        bool show = !hideText;

        if (catchNumberText != null)
            catchNumberText.enabled = show;

        releaseMagnitudeText.enabled = show;
        smoothedXVelocityText.enabled = show;
        lowestYText.enabled = show;
        impactMagnitudeText.enabled = show;

        releaseDirectionToggle.gameObject.SetActive(show);
        autoPauseToggle.gameObject.SetActive(show);
        spikePauseToggle.gameObject.SetActive(show);

        playbackEventEntries.parent.parent.gameObject.SetActive(show);
        xVelocityEntries.parent.parent.gameObject.SetActive(show);

        if (hideText)
        {
            ballMagnitudeText.enabled = false;
            HideArrow();
        }
    }
}
