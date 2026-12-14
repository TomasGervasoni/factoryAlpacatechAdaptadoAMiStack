# Regla de modelos para las tandas (decisión de Tomás: a criterio de Claude)

1. Cada tarea corre primero con NVIDIA Nemotron 3 Ultra bajo guard.
2. Se pasa a Claude solo si: Nemotron falla 2 veces en la misma tarea, build o tests quedan rojos, o falla el guard.
3. Claude arregla lo mínimo y devuelve el resto a Nemotron.
4. Nunca commitear en el repo de una tanda mientras corre (el guard lo toma como violación).
5. Si Nemotron o una API se corta (429, clave inválida), avisar a Tomás.
Aplicada en: `EcommercewebYnetcore/logs/agents/chain7*.sh` (Nemotron, luego mistral, luego parar) y `logs/agents/chain-p9.sh`.
