using Microsoft.AspNetCore.Identity;

namespace FinancialControl.Infrastructure.Usuarios;

/// <summary>Mensagens do Identity em português. Os códigos (Code) continuam os originais.</summary>
public class DescritorDeErrosEmPortugues : IdentityErrorDescriber
{
    private static IdentityError Erro(string codigo, string mensagem) => new() { Code = codigo, Description = mensagem };

    public override IdentityError DefaultError() =>
        Erro(nameof(DefaultError), "Não foi possível concluir a operação.");

    public override IdentityError DuplicateEmail(string email) =>
        Erro(nameof(DuplicateEmail), "Este e-mail já está cadastrado.");

    // O nome de usuário é o próprio e-mail: a mensagem é a mesma do e-mail repetido.
    public override IdentityError DuplicateUserName(string userName) =>
        Erro(nameof(DuplicateUserName), "Este e-mail já está cadastrado.");

    public override IdentityError InvalidEmail(string? email) => Erro(nameof(InvalidEmail), "E-mail inválido.");

    public override IdentityError InvalidUserName(string? userName) =>
        Erro(nameof(InvalidUserName), "E-mail inválido.");

    public override IdentityError PasswordTooShort(int length) =>
        Erro(nameof(PasswordTooShort), $"A senha deve ter ao menos {length} caracteres.");

    public override IdentityError PasswordRequiresUpper() =>
        Erro(nameof(PasswordRequiresUpper), "A senha deve ter ao menos uma letra maiúscula.");

    public override IdentityError PasswordRequiresLower() =>
        Erro(nameof(PasswordRequiresLower), "A senha deve ter ao menos uma letra minúscula.");

    public override IdentityError PasswordRequiresDigit() =>
        Erro(nameof(PasswordRequiresDigit), "A senha deve ter ao menos um número.");

    public override IdentityError PasswordRequiresNonAlphanumeric() =>
        Erro(nameof(PasswordRequiresNonAlphanumeric), "A senha deve ter ao menos um símbolo.");

    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) =>
        Erro(nameof(PasswordRequiresUniqueChars), $"A senha deve ter ao menos {uniqueChars} caracteres diferentes.");

    public override IdentityError InvalidToken() => Erro(nameof(InvalidToken), "Token inválido.");

    public override IdentityError ConcurrencyFailure() =>
        Erro(nameof(ConcurrencyFailure), "O usuário foi alterado por outra operação. Tente de novo.");
}
