using UnityEditor;

/// Resources/Kit/Chars 의 캐릭터 모형은 코드에서 바로 동작을 틀 수 있게 옛 방식(Legacy) 동작으로 들여온다.
public class KitImport : AssetPostprocessor
{
    private void OnPreprocessModel()
    {
        if (!assetPath.Contains("/Resources/Kit/Chars/")) return;
        var model = (ModelImporter)assetImporter;
        model.animationType = ModelImporterAnimationType.Legacy;
        model.importAnimation = true;
        model.materialImportMode = ModelImporterMaterialImportMode.None;   // 재질은 코드가 입힌다
    }
}
