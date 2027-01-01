#nullable enable annotations
namespace Snippet;
internal class Animal
{
    public string Species;
    public Animal(string species)
    {
        this.Species = species;
    }
    public string GetSpecies()
    {
        return this.Species;
    }
}
