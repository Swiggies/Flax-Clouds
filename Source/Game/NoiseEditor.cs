using System;
using System.Collections.Generic;
using FlaxEditor.CustomEditors;
using FlaxEditor.CustomEditors.Editors;
using FlaxEngine;
using FlaxEditor.GUI;
using FlaxEditor.CustomEditors.Elements;

namespace Game;

/// <summary>
/// NoiseEditor Script.
/// </summary>
[CustomEditor(typeof(CloudData))]
public class NoiseEditor : GenericEditor
{
    public enum ColorChannel { R, G, B, A }
    private int visibleChannel = 0;
    private IntegerValueElement cellsA, cellsB, cellsC;
    private SliderElement persistence;
    private CloudData cloudData;

    public override void Initialize(LayoutElementsContainer layout)
    {
        base.Initialize(layout);

        //cloudData = Values[0] as CloudData;

        //var channelEnum = layout.Enum(typeof(ColorChannel));
        //channelEnum.ComboBox.Value = 0;
        //channelEnum.ComboBox.SelectedIndexChanged += ChannelValueChanged;

        //cellsA = layout.IntegerValue("Cells A");
        //cellsA.Value = (int)cloudData.ComputeData[visibleChannel].cellsA;
        //cellsA.IntValue.ValueChanged += CellsValueChanged;
        //cellsA.IntValue.MinValue = 1;
        //cellsA.IntValue.MaxValue = 16;

        //cellsB = layout.IntegerValue("Cells B");
        //cellsB.Value = (int)cloudData.ComputeData[visibleChannel].cellsB;
        //cellsB.IntValue.ValueChanged += CellsValueChanged;
        //cellsB.IntValue.MaxValue = 16;
        //cellsB.IntValue.MinValue = 1;

        //cellsC = layout.IntegerValue("Cells C");
        //cellsC.Value = (int)cloudData.ComputeData[visibleChannel].cellsC;
        //cellsC.IntValue.ValueChanged += CellsValueChanged;
        //cellsC.IntValue.MaxValue = 16;
        //cellsC.IntValue.MinValue = 1;
        //cellsC.IntValue.EditEnd += CellsValueChanged;

        //persistence = layout.Slider("Persistence");
        //persistence.Value = (int)cloudData.ComputeData[visibleChannel].persistence;
        //persistence.Slider.MaxValue = 1.0f;
        //persistence.Slider.MinValue = 0.0f;
        //persistence.Slider.ValueChanged += CellsValueChanged;
    }

    private void CellsValueChanged()
    {
        cloudData.ComputeData[visibleChannel].cellsA = (uint)cellsA.Value;
        cloudData.ComputeData[visibleChannel].cellsB = (uint)cellsB.Value;
        cloudData.ComputeData[visibleChannel].cellsC = (uint)cellsC.Value;
        cloudData.ComputeData[visibleChannel].persistence = persistence.Value;
    }

    private void ChannelValueChanged(FlaxEditor.GUI.ComboBox obj)
    {
        visibleChannel = obj.SelectedIndex;
        cellsA.Value = (int)cloudData.ComputeData[visibleChannel].cellsA;
        cellsB.Value = (int)cloudData.ComputeData[visibleChannel].cellsB;
        cellsC.Value = (int)cloudData.ComputeData[visibleChannel].cellsC;
        persistence.Value = cloudData.ComputeData[visibleChannel].persistence;
    }
}
