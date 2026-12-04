# Ассеты и лицензии

[К README](../README.md)

В этой копии я заменил часть графики, звуков и готовых моделей. Текстуры сгенерированы, звуки синтезированы, а упрощённые модели собраны по каталогу предметов. Имена файлов, ключи контента и координаты в атласах сохранены, чтобы ссылки Unity продолжили работать. Для неба используется встроенный **Default-Skybox**. [Список замен](ASSET_INVENTORY.tsv)

Здесь нет Minecraft JAR, архивов Bare Bones и Unique Dark и распакованных материалов из них, графики Retro Inventory, Fantasy Skybox и SDK PluginYourGames. Некоторые имена в ключах остались для совместимости с существующими ссылками.

## Что используется в репозитории

- **FastNoiseLite** - MIT. **LZStringCSharp** - Unlicense. [Уведомление FastNoiseLite](../client/Assets/Game/Scripts/World/FastNoiseLite.cs), [лицензия LZStringCSharp](../client/Assets/Game/lz-string-csharp-master/lz-string-csharp-master/LICENSE)
- **Exo 2** и **Liberation Sans** - SIL Open Font License. [Exo 2](../client/Assets/Game/Fonts/Exo2/OFL.txt), [Liberation Sans](../client/Assets/TextMesh%20Pro/Fonts/LiberationSans%20-%20OFL.txt)
- **TextMesh Pro Essentials** из Unity UI - Unity Companion License. Copyright © 2015-2020 Unity Technologies ApS. [Полный текст лицензии и уведомление uGUI](../client/Assets/TextMesh%20Pro/Unity%20Companion%20License.txt)
- **NativeWebSocket 2.0.7** - MIT. Ревизия и зависимости Unity закреплены в lockfile. [Манифест закреплённой версии](https://raw.githubusercontent.com/endel/NativeWebSocket/c612a4fef60f2ae57614b73202d2d261ba56aa3e/package.json), [Unity lockfile](../client/Packages/packages-lock.json)
- **Пакеты npm** устанавливаются вместе с их лицензионными файлами. Версии и объявления лицензий записаны в [npm lockfile](../server/package-lock.json).

Эти лицензии относятся к соответствующим сторонним компонентам. Общая лицензия на переиспользование исходников Voxalon пока не задана.
