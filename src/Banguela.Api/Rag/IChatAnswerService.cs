using Banguela.Api.Contracts;

namespace Banguela.Api.Rag;

public interface IChatAnswerService
{
    ChatResponse Respond(ChatRequest request);
}
