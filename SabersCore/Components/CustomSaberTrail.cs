using SabersCore.Models;
using SabersCore.Utilities.Extensions;
using UnityEngine;
using Zenject;

namespace SabersCore.Components;

public class CustomSaberTrail : SaberTrail
{
    private readonly SaberMovementData customTrailMovementData = new();
    // Unity 6 (Beat Saber 1.46) forbids creating a MaterialPropertyBlock in a MonoBehaviour field initializer
    private MaterialPropertyBlock? materialPropertyBlock;
    private MaterialPropertyBlock MaterialPropertyBlock => materialPropertyBlock ??= new();

    private TimeHelper timeHelper = null!;
    private Transform trailTop = null!;
    private Transform trailBottom = null!;
    private ITrailData trailData = null!;

    [Inject]
    public void Construct(
        TimeHelper timeHelper,
        InitData initData)
    {
        this.timeHelper = timeHelper;
        trailTop = initData.TrailTop;
        trailBottom = initData.TrailBottom;
        trailData = initData.TrailData;
        gameObject.layer = 12;
        _movementData = customTrailMovementData;
    }

    public float OverrideWidth { private get; set; } = 1f;
    public bool UseWidthOverride { private get; set; }
    
    public ITrailData TrailData => trailData;

    public void SetColorScheme(ColorScheme colorScheme)
    {
        foreach (var provider in trailData.ColorProviders) 
            SetColor(provider.GetColorInfo(colorScheme));
    }
    
    public void SetBoostColors(ColorScheme colorScheme, bool isBoostOn)
    {
        foreach (var provider in trailData.ColorProviders) 
            SetColor(provider.GetPropertiesWithBoostColors(colorScheme, isBoostOn));
    }

    public void SetSpecificColor(Color color)
    {
        foreach (var provider in trailData.ColorProviders) 
            SetColor(provider.GetDefault());
    }
    
    private void SetColor(TrailColorInfo trailColorInfo)
    {
        if (trailColorInfo.ApplyToVertexColor) _color = trailColorInfo.Color;
        MaterialPropertyBlock.SetColor(trailColorInfo.PropertyName, trailColorInfo.Color);
        _trailRenderer._meshRenderer.SetPropertyBlock(MaterialPropertyBlock, trailColorInfo.MaterialIndex);
    }
    
    private new void Start()
    {
        // Ignored
    }

    private void Update()
    {
        if (!gameObject.activeInHierarchy) return;

        var topPos = trailTop.position;
        var bottomPos = trailBottom.position;
        
        customTrailMovementData.AddNewData(
            topPos,
            UseWidthOverride ? GetOverrideWidthBottom(OverrideWidth) : bottomPos,
            timeHelper.Time);

        return;
        
        Vector3 GetOverrideWidthBottom(float trailWidth)
        {
            float distance = Vector3.Distance(topPos, bottomPos);
            return distance.Approximately(0) ? bottomPos 
                : Vector3.LerpUnclamped(topPos, bottomPos, trailWidth / distance);
        }
    }
    
    public record InitData(Transform TrailTop, Transform TrailBottom, ITrailData TrailData);
}