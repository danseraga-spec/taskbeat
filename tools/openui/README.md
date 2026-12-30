# Макеты Taskbeat

Эти инструменты запускаются отдельно. Плеер написан на WPF, в Windows-сборке нет Node, Python и серверов для моделей.

## Thesys

Из этой папки выполните `npm ci --ignore-scripts` и `npm run preview`. Небольшой макет шапки и плиток из `home.openui` рендерится в `preview.html` локально. Реальный экран с отрисовкой пластинки и новогодней сцены находится в `app/Hub/HomePage.cs` и `app/Hub/Sleeve.cs`.

## W&B OpenUI

На рабочем ПК установлен Python 3.11. Сервер запускается через `start-wandb.cmd`, доступен на http://127.0.0.1:7878 и останавливается по Ctrl+C. Для генерации нужен отдельно подключённый провайдер или запущенная локальная модель Ollama. Не отправляйте в модель секреты и пользовательские данные.

Чтобы восстановить окружение на другом компьютере, выполните в этой папке

```powershell
git clone https://github.com/wandb/openui.git wandb
git -C wandb checkout 42d7ab4ab6650433486dfb12eb3783c393a3e475
py -3.11 -m venv .venv
.\.venv\Scripts\python.exe -m pip install .\wandb\backend "peewee<4" "openai<2" "fastapi-sso<0.17"
```
