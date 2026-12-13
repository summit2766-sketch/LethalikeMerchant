using UnityEditor;

/// Resources/Rigs 의 용병 몸은 뼈대만 들여온다.
/// Resources/Kit/Chars 의 캐릭터 모형은 코드에서 바로 동작을 틀 수 있게 옛 방식(Legacy) 동작으로 들여온다.
public class KitImport : AssetPostprocessor
{
    public override uint GetVersion() { return 3; }   // 들여오는 방식을 바꾸면 숫자를 올려 다시 들여오게 한다

    private void OnPreprocessModel()
    {
        var model = (ModelImporter)assetImporter;
        if (assetPath.Contains("/Resources/Rigs/"))
        {
            // 용병 몸: 뼈대만 쓰고 동작은 코드가 뼈를 직접 돌려 만든다.
            model.animationType = ModelImporterAnimationType.Generic;   // None으로 하면 뼈대가 빠진 굳은 모형이 된다
            model.avatarSetup = ModelImporterAvatarSetup.NoAvatar;
            model.importAnimation = false; model.importBlendShapes = false;
            model.materialImportMode = ModelImporterMaterialImportMode.None;
            return;
        }
        if (assetPath.Contains("/Resources/Kit/Q/")) { model.bakeAxisConversion = true; return; }   // Quaternius 가구: 눕지 않게 축을 미리 맞춘다
        if (!assetPath.Contains("/Resources/Kit/Chars/")) return;
        model.animationType = ModelImporterAnimationType.Legacy;
        model.importAnimation = true;
        model.materialImportMode = ModelImporterMaterialImportMode.None;   // 재질은 코드가 입힌다
    }
}
