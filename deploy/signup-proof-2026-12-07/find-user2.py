import json, boto3
c=boto3.client("cognito-idp", region_name="us-east-1")
r=c.list_users(UserPoolId="us-east-1_MRv5xL2l5", Filter='email = "gtmproof62142745@euploading.com"', Limit=5)
print(json.dumps(r.get("Users", []), default=str, indent=2))
