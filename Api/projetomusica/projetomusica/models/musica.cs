namespace projetomusica.models
{
    public class User 
    { 
        public string Username { get; set; } = string.Empty; 
        public string Password { get; set; } = string.Empty; 
    }

    public class ConcertoInfo 
    { 
        public string Nome { get; set; } = string.Empty; 
        public int BilhetesDisponiveis { get; set; } 
        public decimal Preco { get; set; } 
    }

    public class BilheteRequest 
    { 
        public string NomeConcerto { get; set; } = string.Empty; 
        public int Quantidade { get; set; } = 1;
    }

    public class BilheteResponse 
    { 
        public string Id { get; set; } = string.Empty; 
        public string Status { get; set; } = string.Empty; 
        public decimal ValorTotal { get; set; }
    }
}
