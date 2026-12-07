import json
import boto3

c = boto3.client("cognito-idp", region_name="us-east-1")
email = "signup-proof-20261207a@mailinator.com"
r = c.list_users(
    UserPoolId="us-east-1_MRv5xL2l5",
    Filter=f'email = "{email}"',
    Limit=5,
)
print(json.dumps(r.get("Users", []), default=str, indent=2))
