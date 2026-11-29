using UnityEngine;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using UnityEditor;
using UnityEngine.Rendering;
using UnityEngine.Serialization;

[CreateAssetMenu(fileName = "ORLMaterialConverterPreset", menuName = "Shader/orels1/Material Converter Preset", order = 0)]
public class ORLMaterialConverterPreset : ScriptableObject
{
    public ORLMaterialConverterPreset parent;
    public Shader sourceShader;
    public List<Shader> sourceAlternatives;
    public Shader targetShader;
    public List<Shader> targetAlternatives;
    public enum PropertyType
    {
        Number,
        Color,
        Vector,
        Texture2D,
        Texture3D,
        TextureCube,
        Keyword,
    }

    public enum TransferType
    {
        Copy,
        Set
    }

    public enum TextureChannel
    {
        R,
        G,
        B,
        A
    }

    public enum VectorChannel
    {
        X,
        Y,
        Z,
        W
    }

    public enum ConversionType
    {
        Copy,
        OneMinus,
        FlatValue,
    }

    [Serializable]
    public struct TextureConverterSetup
    {
        public TextureChannel sourceChannel;
        public TextureChannel targetChannel;
        public ConversionType conversionType;
        public float convertedValue;
    }

    [Serializable]
    public struct VectorConverterSetup
    {
        public VectorChannel sourceChannel;
        public VectorChannel targetChannel;
        public ConversionType conversionType;
        public float convertedValue;
    }

    [Serializable]
    public struct PropertyMap
    {
        public PropertyType type;
        public string sourceName;
        public string targetName;
        public TransferType transferType;
        public float transferValue;
        public Vector4 transferVectorValue;
        [FormerlySerializedAs("keywordBackigPropertyName")]
        public string keywordBackingPropertyName;
        public List<TextureConverterSetup> textureConverterSetup;
        public List<VectorConverterSetup> vectorConverterSetup;
        public string note;
    }

    public List<PropertyMap> propertyMaps = new List<PropertyMap>();

    public Material Convert(Material sourceMaterial, bool inPlace = false)
    {
        var newMat = new Material(targetShader);
        newMat.CopyMatchingPropertiesFromMaterial(sourceMaterial);
        
        var sourceProps = new Dictionary<string, (int index, ShaderPropertyType propertyType)>();
        var sourceMatShader = sourceMaterial.shader;
        var sourceIds = sourceMatShader.GetPropertyCount();
        for (int i = 0; i < sourceIds; i++)
        {
            var propName =  sourceMatShader.GetPropertyName(i);
            var propType = sourceMatShader.GetPropertyType(i);
            sourceProps.Add(propName, (i, propType));
        }

        var finalPropMaps =  new List<PropertyMap>(propertyMaps);
        if (parent != null)
        {
            finalPropMaps.AddRange(parent.propertyMaps);
        }

        var conversionLog = new StringBuilder();

        // Perform manual conversions where necessary
        foreach (var propertyMap in finalPropMaps)
        {
            var sourcePropType = ShaderPropertyType.Float;
            // some props only exist as a target, in Set mode, so the type does not matter
            if (sourceProps.TryGetValue(propertyMap.sourceName, out var prop))
            {
                sourcePropType = prop.propertyType;
            }
            switch (propertyMap.type)
            {
                case PropertyType.Number:
                    if (propertyMap.transferType == TransferType.Copy)
                    {
                        newMat.SetFloat(propertyMap.targetName, sourceMaterial.GetFloat(propertyMap.sourceName));
                    }
                    else
                    {
                        newMat.SetFloat(propertyMap.targetName, propertyMap.transferValue);
                    }
                    break;
                case PropertyType.Color:
                    if (propertyMap.transferType == TransferType.Copy)
                    {
                        newMat.SetColor(propertyMap.targetName, sourceMaterial.GetColor(propertyMap.sourceName));
                    }
                    else
                    {
                        newMat.SetColor(propertyMap.targetName, new Color(propertyMap.transferValue, propertyMap.transferValue, propertyMap.transferValue));
                    }
                    break;
                case PropertyType.Vector:
                    if (propertyMap.transferType == TransferType.Copy)
                    {
                        // if source type isn't a vector - special conversions are required
                        if (sourcePropType != ShaderPropertyType.Vector)
                        {
                            var sourceVal = 0f;
                            switch (sourcePropType)
                            {
                                case ShaderPropertyType.Int:
                                    sourceVal = sourceMaterial.GetInteger(propertyMap.sourceName);
                                    break;
                                default:
                                    sourceVal = sourceMaterial.GetFloat(propertyMap.sourceName);
                                    break;
                            }

                            // simply spread to all channels
                            if (propertyMap.vectorConverterSetup.Count == 0)
                            {
                                conversionLog.AppendLine($"No Vector converters specified, writing Vector ({sourceVal}, {sourceVal}, {sourceVal}, {sourceVal}) to {propertyMap.targetName}");
                                newMat.SetVector(propertyMap.targetName, new Vector4(sourceVal, sourceVal, sourceVal, sourceVal));
                                break;
                            }

                            var newVector = Vector4.zero;
                            // use remapping rules otherwise
                            foreach (var converter in propertyMap.vectorConverterSetup)
                            {
                                switch (converter.conversionType)
                                {
                                    case ConversionType.OneMinus:
                                    case ConversionType.Copy:
                                        newVector[(int)converter.targetChannel] = sourceVal;
                                        if (converter.conversionType == ConversionType.OneMinus)
                                        {
                                            newVector[(int)converter.targetChannel] = 1.0f-sourceVal;
                                        }
                                        conversionLog.AppendLine($"Mapping {propertyMap.sourceName} to {propertyMap.targetName}[{converter.targetChannel}] as {newVector[(int)converter.targetChannel]}");
                                        break;
                                    case ConversionType.FlatValue:
                                        conversionLog.AppendLine($"Writing {propertyMap.targetName}[{converter.targetChannel}] as {converter.convertedValue}");
                                        newVector[(int)converter.targetChannel] = converter.convertedValue;
                                        break;
                                }
                            }
                            conversionLog.AppendLine($"Writing packed Vector ({newVector.x}, {newVector.y}, {newVector.z}, {newVector.w}) to {propertyMap.targetName}");
                            newMat.SetVector(propertyMap.targetName, newVector);
                            break;
                        }
                        
                        conversionLog.AppendLine($"Transferring {propertyMap.sourceName} Vector to {propertyMap.targetName}");
                        newMat.SetVector(propertyMap.targetName, sourceMaterial.GetVector(propertyMap.sourceName));
                    }
                    else
                    {
                        conversionLog.AppendLine($"Writing Vector ({propertyMap.transferVectorValue}) to {propertyMap.targetName}");
                        newMat.SetVector(propertyMap.targetName, propertyMap.transferVectorValue);
                    }
                    break;
                case PropertyType.Texture2D:
                    var allTextureSources = finalPropMaps.Where(map => map.targetName == propertyMap.targetName).ToList();
                    // Already transferred this texture
                    if (allTextureSources.IndexOf(propertyMap) > 0) break;
                    conversionLog.AppendLine($"Transfering texture: {propertyMap.sourceName} -> {propertyMap.targetName}");
                    // If just need to re-assign the texture
                    if (allTextureSources.Count == 1)
                    {
                        conversionLog.AppendLine($"Only one source for {propertyMap.targetName}");
                        var allChannelsMatch = propertyMap.textureConverterSetup.All(c => c.sourceChannel == c.targetChannel && c.conversionType == ConversionType.Copy);
                        if (allChannelsMatch)
                        {
                            conversionLog.AppendLine($"All channels match for {propertyMap.targetName}");
                            newMat.SetTexture(propertyMap.targetName, sourceMaterial.GetTexture(propertyMap.sourceName));
                            conversionLog.AppendLine($"Assigning original texture from {propertyMap.sourceName} to {propertyMap.targetName}");
                        }
                        else
                        {
#if ORL_SHADER_INSPECTOR
                            var newTexture = CombineTexture(sourceMaterial, propertyMap, finalPropMaps, conversionLog);
                            newMat.SetTexture(propertyMap.targetName, newTexture);
                            conversionLog.AppendLine($"Assigning repacked texture to {propertyMap.targetName}");
#endif
                        }
                    }
                    else
                    {
#if ORL_SHADER_INSPECTOR
                        var newTexture = CombineTexture(sourceMaterial, propertyMap, finalPropMaps, conversionLog);
                        newMat.SetTexture(propertyMap.targetName, newTexture);
                        conversionLog.AppendLine($"Assigning repacked texture to {propertyMap.targetName}");
#endif
                    }
                    break;
                case PropertyType.Texture3D:
                    break;
                case PropertyType.TextureCube:
                    break;
                case PropertyType.Keyword:
                    if (propertyMap.transferType == TransferType.Copy)
                    {
                        var isEnabled = sourceMaterial.IsKeywordEnabled(propertyMap.sourceName);
                        newMat.SetFloat(propertyMap.keywordBackingPropertyName, isEnabled ? 1 : 0);
                        newMat.SetKeyword(new LocalKeyword(targetShader, propertyMap.targetName), isEnabled);
                    }
                    else
                    {
                        var isEnabled = propertyMap.transferValue > 0;
                        newMat.SetFloat(propertyMap.keywordBackingPropertyName, isEnabled ? 1 : 0);
                        newMat.SetKeyword(new LocalKeyword(targetShader, propertyMap.targetName), isEnabled);
                    }
                    break;
            }
        }

        if (inPlace)
        {
            sourceMaterial.shader = newMat.shader;
            sourceMaterial.CopyMatchingPropertiesFromMaterial(newMat);
        }
        
        Debug.Log($"Converted material {sourceMaterial.name} to {targetShader.name}\n\nConversion Report: \n{conversionLog}");

        return newMat;
    }

    private Texture2D CombineTexture(Material sourceMaterial, PropertyMap propertyMap, List<PropertyMap> propertyMaps, StringBuilder conversionLog)
    {
#if ORL_SHADER_INSPECTOR
        var textures = new Texture2D[4];
        var channels = new int[4];
        var values = new float[4];
        var inverts = new bool[4];
        var sourceSrgb = new bool[4];

        var allTextureSources = propertyMaps.Where(map => map.targetName == propertyMap.targetName).ToList();

        foreach (var textureEntry in allTextureSources)
        {
            foreach (var setup in textureEntry.textureConverterSetup)
            {
                conversionLog.AppendLine($"Transfering texture: {textureEntry.sourceName}[{setup.sourceChannel}]({setup.convertedValue}) -> {propertyMap.targetName}[{setup.targetChannel}]");
                textures[(int)setup.targetChannel] = setup.conversionType == ConversionType.FlatValue ? null : (Texture2D)sourceMaterial.GetTexture(textureEntry.sourceName);
                channels[(int)setup.targetChannel] = (int)setup.sourceChannel;
                values[(int)setup.targetChannel] = setup.convertedValue;
                inverts[(int)setup.targetChannel] = setup.conversionType == ConversionType.OneMinus;

                sourceSrgb[(int)setup.targetChannel] = textures[(int)setup.targetChannel] != null && AssetImporter.GetAtPath(AssetDatabase.GetAssetPath(textures[(int)setup.targetChannel])) is TextureImporter importer && importer.sRGBTexture;
            }
        }

        var size = 2048;
        var folder = AssetDatabase.GetAssetPath(sourceMaterial);
        folder = folder.Substring(0, folder.LastIndexOf("/"));
        var texName = propertyMap.sourceName == null ? "" : sourceMaterial.GetTexture(propertyMap.sourceName).name;
        var savePath = folder + "/" + texName;
        if (texName == "")
        {
            savePath += GUID.Generate().ToString();
        }
        savePath += ".png";

        var newTexture = ORL.Drawers.TexturePacker.PackTexture(
            textures,
            channels,
            values,
            inverts,
            sourceSrgb,
            false,
            size,
            savePath
        );

        return newTexture;
#else
        return null;
#endif
    }
}