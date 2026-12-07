function Test-ShaderGeneratorPath([string] $Path) {
    $Path -cmatch '^(?:res://)?(?:world/materials/model_paint/.+|world/voyage/pipeline_preparation/.+|world/materials/authoring/BakeRuntimeShaderPrograms)\.cs$'
}
