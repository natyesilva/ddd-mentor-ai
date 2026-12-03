# ADR 0002 — Mentor de IA: resposta síncrona com retry e limites de custo

- **Status:** aceito
- **Data:** 2026-12-02

## Contexto

Na fase 1 o usuário já gravava mensagens numa `StudySession`, mas ninguém respondia. A fase 2 coloca um modelo de linguagem como mentor. Ela traz três riscos que não existiam antes:

1. **Custo variável por requisição.** Cada resposta custa tokens, e um usuário (ou um bug) pode gerar uma conta alta.
2. **Dependência externa lenta e falível.** O provedor pode demorar, recusar ou cair.
3. **Perda de dados.** Se a falha do provedor derrubar a requisição inteira, a pergunta do usuário some.

## Opções consideradas

1. **Síncrona no `POST /messages`, com retry explícito.** Grava a pergunta, chama o mentor e grava a resposta, tudo na mesma requisição. Se o mentor falhar, a pergunta fica salva e `POST /mentor-reply` pede a resposta de novo.
2. **Assíncrona (202 + worker).** Grava a pergunta e uma pendência numa outbox, e um `BackgroundService` gera a resposta. O cliente faz polling ou recebe SSE.

## Decisão

Opção 1.

- **Porta e adaptador.** `IMentorAssistant` fica na Application e `ClaudeMentorAssistant` na Infrastructure (SDK oficial `Anthropic`). O adaptador só traduz: falha, recusa ou resposta vazia viram `MentorUnavailableException`.
- **O prompt é regra do produto, não do provedor.** `MentorConversation` (Application) monta o prompt de sistema por `StudyLevel` e a janela do histórico. Trocar de provedor não mexe nisso, e os testes cobrem o conteúdo enviado.
- **Dois commits.** O primeiro grava a pergunta do usuário e o segundo grava a resposta. A falha do provedor nunca apaga a pergunta.
- **Invariante do agregado.** `StudySession.AddMentorReply` só aceita resposta quando a mensagem mais recente (por `CreatedAt`) é do usuário. Isso impede resposta em sessão vazia e duas respostas seguidas. O usuário pode mandar várias mensagens antes de uma resposta: bloquear prenderia o usuário quando o provedor estivesse fora. Mensagens seguidas do usuário são unidas num único turno ao montar o histórico.
- **Limites de custo** (seção `Mentor`, configuráveis):

  | Limite | Padrão | Onde é aplicado |
  |---|---|---|
  | Tokens por resposta (`max_tokens`) | 1024 | Enviado ao provedor |
  | Mensagens de histórico | 20 | `MentorConversation.Window` |
  | Tokens por sessão (entrada + saída) | 50.000 | Antes da chamada, por `StudySession.TokensUsed` |
  | Respostas por usuário por dia (UTC) | 30 | Antes da chamada, por consulta às mensagens do mentor |

  Os tokens cobrados ficam gravados em cada resposta (`Message.InputTokens`/`OutputTokens`, value object `TokenUsage`). Isso dá base para o teto por sessão e para auditoria de custo.
- **Modelo:** Claude Opus 5.5 (`claude-opus-5-5`), com esforço `low`. Nesse modelo o thinking não pode ser desligado e conta dentro de `max_tokens`. Esforço baixo reduz o risco de o raciocínio consumir o teto e a resposta sair vazia. O modelo é configurável em `Anthropic:Model`.
- **Chave:** `Anthropic:ApiKey` via user-secrets ou `Anthropic__ApiKey`. Sem chave a API sobe e o mentor responde como indisponível.
- **Timeout e retries:** 60 s por tentativa e 1 retry do SDK. O usuário espera a resposta, então o tempo total precisa de teto.

## Consequências

- (+) Um único endpoint entrega pergunta e resposta, sem infraestrutura nova (fila, worker, polling).
- (+) Tudo que importa é testável sem rede: invariante no domínio; limites, falha do provedor e conteúdo do prompt na Application, com fake do `IMentorAssistant`.
- (+) A falha do provedor degrada para "mensagem salva, resposta pendente", com retry explícito.
- (−) A requisição HTTP fica aberta enquanto o modelo responde (alguns segundos, no máximo cerca de 2 min com retry). Isso não escala para muitos usuários simultâneos. A evolução natural é streaming (SSE) no mesmo fluxo ou a opção 2.
- (−) **Os tetos são checados antes da chamada.** A resposta que cruza o teto da sessão é aceita, então o total pode passar do teto em até uma resposta (contexto + `max_tokens`). Pela mesma razão, chamadas simultâneas do mesmo usuário podem passar do limite diário em poucas respostas. Para um controle de custo é aceitável; o teto exato exigiria reserva de cota antes da chamada.
- (−) **Sem concorrência otimista** (pendência já registrada no ADR 0001). Dois `POST /mentor-reply` simultâneos podem gerar duas respostas pagas, e a invariante só vale dentro de cada requisição. O `xmin` do PostgreSQL como row version resolveria.
- (−) Tokens cobrados numa resposta que falha depois da chamada (texto vazio, recusa, erro no segundo commit) não ficam gravados e não entram no teto da sessão.
- (−) Uma resposta cortada por `max_tokens` é aceita como está (só gera log). Se isso aparecer com frequência, suba `MaxOutputTokens` ou baixe o tamanho pedido no prompt.
- (−) O formato de erro continua sendo `ApiResponse` com 400 para tudo. Limite atingido deveria ser 429 e provedor fora 503. Isso faz parte da pendência de unificar os formatos de erro.

## Fora do escopo, de propósito

- **Fallback do servidor para recusas** (`fallbacks` em beta): soma uso de dois modelos na mesma chamada e complica a contabilidade de tokens. Um mentor de DDD dificilmente aciona os classificadores. Hoje uma recusa vira "mentor indisponível" com retry.
- **Prompt caching:** o prompt de sistema é menor que o mínimo cacheável. Vale reavaliar quando o histórico enviado crescer.
- **Resumo de histórico:** a janela fixa de 20 mensagens limita o custo de entrada. Resumir as mensagens antigas melhoraria a memória do mentor em sessões longas.
